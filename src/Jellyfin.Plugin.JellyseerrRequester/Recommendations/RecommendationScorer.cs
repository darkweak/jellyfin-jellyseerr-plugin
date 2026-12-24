using System;
using System.Collections.Generic;
using System.Linq;
using Jellyfin.Plugin.JellyseerrRequester.Api;
using Jellyfin.Plugin.JellyseerrRequester.Virtual;

namespace Jellyfin.Plugin.JellyseerrRequester.Recommendations;

/// <summary>
/// A title the user watched or liked, that recommendations are based on.
/// </summary>
/// <param name="Id">Title.</param>
/// <param name="Name">Name shown in "Because you watched…".</param>
/// <param name="Liked">Whether the user liked it (favorite or thumbs up).</param>
/// <param name="Weight">How much it counts.</param>
public record Seed(VirtualId Id, string Name, bool Liked, double Weight);

/// <summary>
/// What TMDB (through Jellyseerr) relates to a title.
/// </summary>
/// <param name="GenreIds">Genres of the title itself.</param>
/// <param name="Recommended">Titles people who liked it also liked, best first.</param>
/// <param name="Similar">Titles with the same genres and keywords, best first; less reliable.</param>
public record Related(IReadOnlyList<int> GenreIds, IReadOnlyList<SearchItemDto> Recommended, IReadOnlyList<SearchItemDto> Similar);

/// <summary>
/// Ranks titles from what the user watched and liked. Pure functions, no I/O.
/// </summary>
public static class RecommendationScorer
{
    // What was watched this long ago counts half as much as what was watched today...
    private const double HalfLifeDays = 90;

    // ...but never less than this.
    private const double MinRecency = 0.25;
    private const double LikedBonus = 1.0;
    private const double SimilarFactor = 0.4;
    private const double RecommendedBonus = 1.3;

    // Each title already picked because of the same seed lowers the next one, so one title can't fill the row.
    private const double SameSeedPenalty = 0.85;

    // TV has a few combined genres; map them to the movie ones so shows and movies share one taste profile.
    private static readonly Dictionary<int, int[]> TvGenres = new()
    {
        [10759] = new[] { 28, 12 }, // Action & Adventure
        [10765] = new[] { 878, 14 }, // Sci-Fi & Fantasy
        [10768] = new[] { 10752 }, // War & Politics
        [10762] = new[] { 10751 } // Kids
    };

    /// <summary>
    /// How much a watched or liked title counts.
    /// </summary>
    /// <param name="liked">Favorite or thumbs up.</param>
    /// <param name="lastPlayed">When it was last watched, or null when liked without having been watched.</param>
    /// <param name="episodesWatched">Number of episodes watched, or null for a movie.</param>
    /// <param name="now">Current time.</param>
    /// <returns>Weight, above 0.</returns>
    public static double SeedWeight(bool liked, DateTime? lastPlayed, int? episodesWatched, DateTime now)
    {
        var recency = lastPlayed is { } played
            ? Math.Max(MinRecency, Math.Pow(0.5, Math.Max(0, (now - played).TotalDays) / HalfLifeDays))
            : MinRecency;

        // One episode is only a try; five or more count like a movie.
        var engagement = episodesWatched is { } n ? Math.Clamp(0.4 + (0.15 * (n - 1)), 0.4, 1) : 1;
        return (recency * engagement) + (liked ? LikedBonus : 0);
    }

    /// <summary>
    /// Ranks the titles related to the seeds.
    /// </summary>
    /// <param name="seeds">Seeds and their related titles.</param>
    /// <param name="exclude">Titles to leave out (already seen, or disliked).</param>
    /// <param name="max">How many to return.</param>
    /// <returns>Titles with the seed that counted most for each, best first.</returns>
    public static List<(SearchItemDto Item, Seed Because)> Rank(IReadOnlyList<(Seed Seed, Related Related)> seeds, Func<VirtualId, bool> exclude, int max)
    {
        var taste = Taste(seeds);

        var candidates = new Dictionary<VirtualId, Candidate>();
        foreach (var (seed, related) in seeds)
        {
            // A title can be in both lists: count it once per seed.
            var counted = new HashSet<VirtualId>();
            Collect(related.Recommended, 1);
            Collect(related.Similar, SimilarFactor);

            void Collect(IReadOnlyList<SearchItemDto> items, double factor)
            {
                for (var rank = 0; rank < items.Count; rank++)
                {
                    var id = RequesterService.ToVirtualId(items[rank]);
                    if (id.TmdbId <= 0 || !counted.Add(id))
                    {
                        continue;
                    }

                    var points = seed.Weight * factor / (1 + (0.1 * rank));
                    if (!candidates.TryGetValue(id, out var candidate))
                    {
                        candidates[id] = candidate = new Candidate(items[rank]);
                    }

                    candidate.Points += points;
                    if (candidate.Because is null || points > candidate.BestPoints)
                    {
                        candidate.Because = seed;
                        candidate.BestPoints = points;
                    }
                }
            }
        }

        var seedIds = seeds.Select(s => s.Seed.Id).ToHashSet();
        var pool = candidates
            .Where(c => !seedIds.Contains(c.Key) && !exclude(c.Key))
            .Select(c => (c.Value.Item, Because: c.Value.Because!, Score: c.Value.Points * (0.5 + Affinity(c.Value.Item, taste)) * Quality(c.Value.Item)))
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Item.Id)
            .ToList();

        var picked = new List<(SearchItemDto, Seed)>();
        var perSeed = new Dictionary<VirtualId, int>();
        while (picked.Count < max && pool.Count > 0)
        {
            var best = pool.MaxBy(c => c.Score * Math.Pow(SameSeedPenalty, perSeed.GetValueOrDefault(c.Because.Id)));
            pool.Remove(best);
            perSeed[best.Because.Id] = perSeed.GetValueOrDefault(best.Because.Id) + 1;
            picked.Add((best.Item, best.Because));
        }

        return picked;
    }

    /// <summary>
    /// The genres the user watches and likes most.
    /// </summary>
    /// <param name="seeds">Seeds and their related titles.</param>
    /// <returns>Strength per TMDB genre id, 1 for the strongest.</returns>
    public static Dictionary<int, double> Taste(IReadOnlyList<(Seed Seed, Related Related)> seeds)
    {
        var taste = new Dictionary<int, double>();
        foreach (var (seed, related) in seeds)
        {
            var genres = Normalize(related.GenreIds);
            foreach (var genre in genres)
            {
                taste[genre] = taste.GetValueOrDefault(genre) + (seed.Weight / Math.Sqrt(genres.Count));
            }
        }

        var strongest = taste.Count > 0 ? taste.Values.Max() : 1;
        return taste.ToDictionary(t => t.Key, t => t.Value / strongest);
    }

    /// <summary>
    /// Ranks what's related to one title for a user: closest first, moved up when it matches their taste,
    /// more so when it's also among their own recommendations.
    /// </summary>
    /// <param name="related">What's related to the title.</param>
    /// <param name="taste">The user's taste (see <see cref="Taste"/>).</param>
    /// <param name="isRecommended">Whether a title is one of the user's recommendations.</param>
    /// <param name="exclude">Titles to leave out.</param>
    /// <returns>Titles, best first.</returns>
    public static List<SearchItemDto> RankSimilar(Related related, IReadOnlyDictionary<int, double> taste, Func<VirtualId, bool> isRecommended, Func<VirtualId, bool> exclude)
    {
        return Score(related.Recommended, 1).Concat(Score(related.Similar, SimilarFactor))
            .Where(c => c.Id.TmdbId > 0 && !exclude(c.Id))
            .GroupBy(c => c.Id)
            .Select(g => g.MaxBy(c => c.Score))
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Id.TmdbId)
            .Select(c => c.Item)
            .ToList();

        IEnumerable<(VirtualId Id, SearchItemDto Item, double Score)> Score(IReadOnlyList<SearchItemDto> items, double factor)
            => items.Select((item, rank) =>
            {
                var id = RequesterService.ToVirtualId(item);
                return (id, item, factor / (1 + (0.1 * rank)) * (0.5 + Affinity(item, taste)) * Quality(item) * (isRecommended(id) ? RecommendedBonus : 1));
            });
    }

    /// <summary>
    /// Orders a list for a user: its own order counts most, moved up when a title matches their taste.
    /// </summary>
    /// <typeparam name="T">Title type.</typeparam>
    /// <param name="items">Titles, in the list's own order.</param>
    /// <param name="genresOf">A title's TMDB genres.</param>
    /// <param name="taste">The user's taste (see <see cref="Taste"/>); empty for a new user.</param>
    /// <returns>Titles, best first.</returns>
    public static List<T> RankForTaste<T>(IReadOnlyList<T> items, Func<T, IEnumerable<int>> genresOf, IReadOnlyDictionary<int, double> taste)
        => items
            .Select((item, rank) => (item, rank, Score: 1 / (1 + (0.1 * rank)) * (0.5 + Affinity(genresOf(item), taste))))
            .OrderByDescending(i => i.Score)
            .ThenBy(i => i.rank)
            .Select(i => i.item)
            .ToList();

    // 0 to 1: how well the title's genres match what the user watches and likes.
    private static double Affinity(IEnumerable<int> genreIds, IReadOnlyDictionary<int, double> taste)
    {
        var genres = Normalize(genreIds);
        return genres.Count == 0 || taste.Count == 0 ? 0.5 : genres.Average(g => taste.GetValueOrDefault(g));
    }

    // 0 to 1: how well the title's genres match what the user watches and likes.
    private static double Affinity(SearchItemDto item, IReadOnlyDictionary<int, double> taste) => Affinity(item.GenreIds, taste);

    /// <summary>
    /// Fills a row in ranked order while keeping at least half of it, from the start on, for titles that aren't in
    /// the library, as long as there are any: a large library would otherwise crowd them out.
    /// </summary>
    /// <typeparam name="T">Title type.</typeparam>
    /// <param name="ranked">Titles, best first.</param>
    /// <param name="inLibrary">Whether a title is in the library.</param>
    /// <param name="max">Row size.</param>
    /// <returns>The row.</returns>
    public static List<T> Mix<T>(IReadOnlyCollection<T> ranked, Func<T, bool> inLibrary, int max)
    {
        var library = new Queue<(T Item, int Rank)>();
        var missing = new Queue<(T Item, int Rank)>();
        foreach (var (item, rank) in ranked.Select((item, rank) => (item, rank)))
        {
            (inLibrary(item) ? library : missing).Enqueue((item, rank));
        }

        var row = new List<T>();
        var fromLibrary = 0;
        while (row.Count < max && library.Count + missing.Count > 0)
        {
            var useLibrary = missing.Count == 0
                || (library.Count > 0 && library.Peek().Rank < missing.Peek().Rank && (fromLibrary + 1) * 2 <= row.Count + 1);
            fromLibrary += useLibrary ? 1 : 0;
            row.Add((useLibrary ? library : missing).Dequeue().Item);
        }

        return row;
    }

    // 0.7 to 1. Titles without votes yet are treated as average.
    private static double Quality(SearchItemDto item) => 0.7 + (0.03 * Math.Clamp(item.Rating is > 0 ? item.Rating.Value : 6, 0, 10));

    private static List<int> Normalize(IEnumerable<int> genreIds)
        => genreIds.SelectMany(g => TvGenres.TryGetValue(g, out var mapped) ? mapped : new[] { g }).Distinct().ToList();

    private sealed class Candidate
    {
        public Candidate(SearchItemDto item) => Item = item;

        public SearchItemDto Item { get; }

        public double Points { get; set; }

        public double BestPoints { get; set; }

        public Seed? Because { get; set; }
    }
}
