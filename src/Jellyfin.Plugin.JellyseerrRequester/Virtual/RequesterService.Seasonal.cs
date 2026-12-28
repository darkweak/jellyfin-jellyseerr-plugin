using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.JellyseerrRequester.Api;
using Jellyfin.Plugin.JellyseerrRequester.Jellyseerr;
using Jellyfin.Plugin.JellyseerrRequester.Localization;
using Jellyfin.Plugin.JellyseerrRequester.Recommendations;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyseerrRequester.Virtual;

/// <content>Seasonal home page rows: Christmas movies and shows in December, and so on.</content>
public partial class RequesterService
{
    // Below this, a row looks empty: better not to show it.
    private const int MinSeasonalTitles = 6;

    // Keyword ids never change; a name not found is looked up again after a while.
    private static readonly TimeSpan KeywordCacheDuration = TimeSpan.FromDays(7);

    private readonly ConcurrentDictionary<string, (DateTime Expiry, Task<int?> Id)> _keywordIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (DateTime Expiry, Task<List<SeasonalTitle>> Titles)> _seasonCache = new();

    /// <summary>
    /// Gets the rows for the time of year, on the server's date: none outside these periods. The titles are the
    /// most popular ones for the season, ordered for the user from the genres they watch and like.
    /// </summary>
    /// <param name="principal">Current Jellyfin user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rows, possibly none.</returns>
    public async Task<List<SeasonalRowDto>> SeasonalAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        EnsureEnabledFor(principal);
        var rows = new List<SeasonalRowDto>();
        var seasons = SeasonalCalendar.On(DateOnly.FromDateTime(DateTime.Now));
        if (!Config.ShowSeasonalRows || seasons.Count == 0)
        {
            return rows;
        }

        var taste = Guid.TryParse(principal.FindFirstValue(UserIdClaim), out var userId)
            ? _recommendations.TasteOf(userId)
            : new Dictionary<int, double>();
        var max = Math.Clamp(Config.DiscoverItemCount, 1, 60);
        var hideInLibrary = Config.DiscoverHideInLibrary;
        var isChild = ChildMaxAgeFor(principal) is not null;
        var lists = await Task.WhenAll(seasons.Select(async season =>
        {
            try
            {
                return await SeasonTitlesAsync(season).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is JellyseerrException or OperationCanceledException)
            {
                _logger.LogWarning("Jellyseerr Requester: no {Season} seasonal row: {Message}", season.Key, ex.Message);
                return new List<SeasonalTitle>();
            }
        })).ConfigureAwait(false);

        // A title is shown once, in the first row it fits (New Year's Eve after Christmas).
        var shown = new HashSet<VirtualId>();
        foreach (var (season, list) in seasons.Zip(lists))
        {
            var candidates = list.Where(t => !(hideInLibrary && t.Item.InLibrary) && !shown.Contains(ToVirtualId(t.Item.MediaType, t.Item.TmdbId))).ToList();
            var ranked = RecommendationScorer.RankForTaste(candidates, t => t.GenreIds, taste)
                .Select(t => t.Item)

                // A few more than shown, in case some are above a child's age.
                .Take(isChild ? 100 : max * 2)
                .ToList();
            var allowed = await FilterForChildAsync(principal, ranked, i => ToVirtualId(i.MediaType, i.TmdbId), TimeSpan.FromSeconds(8), cancellationToken).ConfigureAwait(false);
            var row = new SeasonalRowDto { List = season.Key, TitleText = new Text(season.Title) };
            row.Results.AddRange(RecommendationScorer.Mix(allowed, i => i.InLibrary, max));
            if (row.Results.Count >= Math.Min(MinSeasonalTitles, max))
            {
                shown.UnionWith(row.Results.Select(i => ToVirtualId(i.MediaType, i.TmdbId)));
                rows.Add(row);
            }
        }

        return rows;
    }

    // The season's popular titles, the same for everyone who uses the same language; cached like the discover rows.
    private Task<List<SeasonalTitle>> SeasonTitlesAsync(Season season)
    {
        var now = DateTime.UtcNow;
        var language = Localizer.ContentLanguage;
        var key = season.Key + "|" + language;
        if (_seasonCache.TryGetValue(key, out var cached) && cached.Expiry > now && !cached.Titles.IsFaulted)
        {
            return cached.Titles;
        }

        var task = SeasonTitlesUncachedAsync(season, language);
        _seasonCache[key] = (now + DiscoverCacheDuration, task);
        return task;
    }

    private async Task<List<SeasonalTitle>> SeasonTitlesUncachedAsync(Season season, string? language)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var keywordIds = await Task.WhenAll(season.Keywords.Select(k => KeywordIdAsync(k, cts.Token))).ConfigureAwait(false);

        // Movies and shows of each keyword, the season's genre last: only to complete the row.
        var sources = keywordIds.OfType<int>()
            .SelectMany((id, priority) => new[] { new Source("movie", "keywords", id, priority), new Source("tv", "keywords", id, priority) })
            .Concat(season.MovieGenre is { } genre ? new[] { new Source("movie", "genre", genre, 0) } : Array.Empty<Source>())
            .ToList();
        if (sources.Count == 0)
        {
            _logger.LogInformation("Jellyseerr Requester: no TMDB keyword found for the {Season} seasonal row", season.Key);
            return new List<SeasonalTitle>();
        }

        var pages = (await Task.WhenAll(sources.Select(s => PageAsync(s, 1))).ConfigureAwait(false)).ToList();
        if (pages.All(p => p is null))
        {
            // Jellyseerr is unreachable, or doesn't support these filters: try again later rather than cache nothing.
            throw new JellyseerrException(502, "no answer for any of the season's lists");
        }

        // A second page of each keyword when the first ones are short; enough for a child too, after their age limit.
        if (pages.Sum(p => p?.Count ?? 0) < 80)
        {
            var more = await Task.WhenAll(sources.Select((s, i) => s.Filter == "keywords" && pages[i] is { Count: >= 20 } ? PageAsync(s, 2) : Task.FromResult<List<SearchItemDto>?>(null))).ConfigureAwait(false);
            pages = pages.Zip(more, (first, second) => (List<SearchItemDto>?)(first ?? new()).Concat(second ?? new()).ToList()).ToList();
        }

        // Interleaved by rank, movies and shows alike; the next keywords are less fitting, so they get fewer places:
        // half as many for the second one, a third for the third.
        var seen = new HashSet<VirtualId>();
        var titles = new List<SeasonalTitle>();
        var ordered = pages
            .SelectMany((page, source) => (page ?? new()).Select((item, rank) => (Item: item, Rank: rank * (sources[source].Priority + 1), Source: source, Filler: sources[source].Filter == "genre")))
            .OrderBy(t => t.Filler)
            .ThenBy(t => t.Rank)
            .ThenBy(t => t.Source)
            .Select(t => t.Item);
        foreach (var item in ordered)
        {
            if (item.Id <= 0 || item.PosterPath is null || item.Status == (int)MediaStatus.Blacklisted || !seen.Add(ToVirtualId(item)))
            {
                continue;
            }

            CacheListedTitle(item, language);
            titles.Add(new SeasonalTitle(ToDiscoverItem(item, null, FindInLibrary(item)), item.GenreIds));
        }

        _logger.LogInformation("Jellyseerr Requester: {Count} titles for the {Season} seasonal row", titles.Count, season.Key);
        return titles;

        async Task<List<SearchItemDto>?> PageAsync(Source source, int page)
        {
            try
            {
                var raw = await _client.DiscoverFilteredAsync(source.MediaType, source.Filter, source.Id, page, cts.Token, language).ConfigureAwait(false);
                return (raw?["results"] as JsonArray ?? new JsonArray())
                    .Select(n => JellyseerrMapper.ToSearchItem(n, source.MediaType))
                    .OfType<SearchItemDto>()
                    .ToList();
            }
            catch (JellyseerrException ex)
            {
                _logger.LogDebug("Jellyseerr Requester: no {Type} with {Filter} {Id} for the {Season} seasonal row: {Message}", source.MediaType, source.Filter, source.Id, season.Key, ex.Message);
                return null;
            }
        }
    }

    // Null when TMDB has no keyword with exactly this name, or when Jellyseerr doesn't answer (not kept then).
    private async Task<int?> KeywordIdAsync(string name, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (!_keywordIds.TryGetValue(name, out var cached) || cached.Expiry <= now || cached.Id.IsFaulted || cached.Id.IsCanceled)
        {
            cached = (now + KeywordCacheDuration, LookUpAsync());
            _keywordIds[name] = cached;
        }

        try
        {
            return await cached.Id.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is JellyseerrException or OperationCanceledException)
        {
            _logger.LogDebug("Jellyseerr Requester: could not look up the TMDB keyword {Name}: {Message}", name, ex.Message);
            return null;
        }

        async Task<int?> LookUpAsync()
        {
            var raw = await _client.SearchKeywordAsync(name, cancellationToken).ConfigureAwait(false);
            return (raw?["results"] as JsonArray ?? new JsonArray())
                .Where(k => string.Equals(k?["name"]?.GetValue<string>(), name, StringComparison.OrdinalIgnoreCase))
                .Select(k => k?["id"]?.GetValue<int>())
                .FirstOrDefault(id => id > 0);
        }
    }

    // Priority: 0 for the first keyword, 1 for the next…
    private sealed record Source(string MediaType, string Filter, int Id, int Priority);

    private sealed record SeasonalTitle(DiscoverItemDto Item, IReadOnlyList<int> GenreIds);
}
