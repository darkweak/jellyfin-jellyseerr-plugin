using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.JellyseerrRequester.Api;
using Jellyfin.Plugin.JellyseerrRequester.Configuration;
using Jellyfin.Plugin.JellyseerrRequester.Jellyseerr;
using Jellyfin.Plugin.JellyseerrRequester.Virtual;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyseerrRequester.Recommendations;

/// <summary>
/// Works out each user's recommendations from what they watched and liked in Jellyfin, and keeps them up to date:
/// recalculated in the background after every few titles seen (configurable), and when a title is liked.
/// </summary>
public sealed class RecommendationService : IHostedService, IDisposable
{
    private const int MaxSeeds = 15;

    // Far more than a row holds: some are left out when shown (age limit…), and with a large library
    // it can take many to find enough titles that aren't in it.
    private const int MaxStored = 200;

    // Events come in bursts (marking a whole show as played): wait for the last one.
    private static readonly TimeSpan Settle = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RelatedCacheDuration = TimeSpan.FromHours(24);

    // TMDB's lists change even when the user watches nothing.
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);

    private readonly JellyseerrClient _client;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserDataManager _userData;
    private readonly ILogger<RecommendationService> _logger;

    private readonly object _lock = new();
    private readonly Dictionary<Guid, UserRecommendations> _users = new();
    private readonly Dictionary<Guid, CancellationTokenSource> _scheduled = new();
    private readonly Dictionary<Guid, Task> _running = new();
    private readonly Dictionary<Guid, DateTime> _lastAttempt = new();
    private readonly ConcurrentDictionary<VirtualId, (DateTime Expiry, Related Related)> _related = new();
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="RecommendationService"/> class.
    /// </summary>
    /// <param name="client">Jellyseerr client.</param>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="userData">User data manager (played, favorites).</param>
    /// <param name="logger">Logger.</param>
    public RecommendationService(JellyseerrClient client, ILibraryManager libraryManager, IUserManager userManager, IUserDataManager userData, ILogger<RecommendationService> logger)
    {
        _client = client;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userData = userData;
        _logger = logger;
    }

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <inheritdoc />
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved += OnUserDataSaved;
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task StopAsync(CancellationToken cancellationToken)
    {
        _userData.UserDataSaved -= OnUserDataSaved;
        _stopping.Cancel();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _userData.UserDataSaved -= OnUserDataSaved;
        _stopping.Cancel();
    }

    /// <summary>
    /// Gets a user's recommendations, calculating them first when there are none yet.
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <param name="budget">How long to wait for a first calculation; it carries on in the background after that.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>When they were calculated, and the titles, best first.</returns>
    public async Task<(DateTime CalculatedAt, IReadOnlyList<RecommendedTitle> Titles)> GetAsync(Guid userId, TimeSpan budget, CancellationToken cancellationToken)
    {
        DateTime calculatedAt;
        bool outdated;
        bool retry;
        lock (_lock)
        {
            var record = Load(userId);
            calculatedAt = record.CalculatedAt;
            outdated = IsOutdated(record);
            retry = !_lastAttempt.TryGetValue(userId, out var last) || DateTime.UtcNow - last > RetryAfter;
        }

        if (outdated)
        {
            var calculation = retry ? RecalculateAsync(userId) : Running(userId);
            if (calculatedAt == default)
            {
                await Task.WhenAny(calculation, Task.Delay(budget, cancellationToken)).ConfigureAwait(false);
            }
        }

        lock (_lock)
        {
            var record = Load(userId);
            return (record.CalculatedAt, record.Titles);
        }
    }

    /// <summary>
    /// Calculates a user's recommendations again now, e.g. from the settings page.
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <returns>Whether they were calculated (false: the previous ones are kept, the log says why), and how many.</returns>
    public async Task<(bool Calculated, int Count)> RecalculateNowAsync(Guid userId)
    {
        DateTime before;
        lock (_lock)
        {
            before = Load(userId).CalculatedAt;
        }

        // One already running started before this click: let it finish, then calculate again.
        await Running(userId).ConfigureAwait(false);
        await RecalculateAsync(userId).ConfigureAwait(false);
        lock (_lock)
        {
            var record = Load(userId);
            return (record.CalculatedAt > before, record.Titles.Count);
        }
    }

    /// <summary>
    /// Gets what's related to one title, ranked for a user from what they watched and liked.
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <param name="id">Movie or series.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Titles the user hasn't seen, best first.</returns>
    public async Task<List<SearchItemDto>> SimilarAsync(Guid userId, VirtualId id, CancellationToken cancellationToken)
    {
        // In the background: the user's taste only refines the order.
        _ = GetAsync(userId, TimeSpan.Zero, CancellationToken.None);
        if (await GetRelatedAsync(id, cancellationToken).ConfigureAwait(false) is not { } related)
        {
            return new List<SearchItemDto>();
        }

        HashSet<string> seen;
        HashSet<string> recommended;
        IReadOnlyDictionary<int, double> taste;
        lock (_lock)
        {
            var record = Load(userId);
            seen = record.Seen.ToHashSet();
            recommended = record.Titles.Select(t => Key(RequesterService.ToVirtualId(t.MediaType, t.TmdbId))).ToHashSet();
            taste = record.Taste ?? new Dictionary<int, double>();
        }

        return RecommendationScorer.RankSimilar(related, taste, i => recommended.Contains(Key(i)), i => i == id || seen.Contains(Key(i)));
    }

    // Records from before the taste was stored are calculated again.
    private static bool IsOutdated(UserRecommendations record) => record.Taste is null || DateTime.UtcNow - record.CalculatedAt > MaxAge;

    /// <summary>
    /// Whether the user has already seen, liked or disliked a library item: no need to recommend it.
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <param name="id">Movie or series.</param>
    /// <returns>True when it shouldn't be recommended.</returns>
    public bool IsKnown(Guid userId, VirtualId id)
        => _userManager.GetUserById(userId) is { } user && IsKnownInLibrary(user, id);

    /// <summary>
    /// Whether the user has seen a title, even if it left the library since.
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <param name="id">Movie or series.</param>
    /// <returns>True when seen.</returns>
    public bool HasSeen(Guid userId, VirtualId id)
    {
        lock (_lock)
        {
            return Load(userId).Seen.Contains(Key(id));
        }
    }

    /// <summary>
    /// Gets the genres a user watches and likes most, as last calculated.
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <returns>Strength per TMDB genre id, 1 for the strongest; empty when not known yet.</returns>
    public IReadOnlyDictionary<int, double> TasteOf(Guid userId)
    {
        lock (_lock)
        {
            return Load(userId).Taste ?? new Dictionary<int, double>();
        }
    }

    // Jellyfin leaves provider ids and user data empty on queried items unless asked for.
    private static DtoOptions WithUserData() => new(false) { EnableUserData = true, Fields = new[] { ItemFields.ProviderIds } };

    // ------------------------------------------------------------------ when to recalculate

    private void OnUserDataSaved(object? sender, UserDataSaveEventArgs e)
    {
        var config = Config;
        if (!(config.ShowRecommendationsRow || config.InjectIntoSimilar) || !JellyseerrClient.IsConfigured || config.IsDisabledFor(e.UserId)
            || e.Item is not (Movie or Episode or Series))
        {
            return;
        }

        switch (e.SaveReason)
        {
            case UserDataSaveReason.PlaybackFinished or UserDataSaveReason.TogglePlayed when e.UserData.Played && e.Item is not Series:
                // Not on Jellyfin's thread: this may query the library.
                _ = Task.Run(() => OnSeen(e.UserId, e.Item));
                break;
            case UserDataSaveReason.TogglePlayed when !e.UserData.Played && e.Item is not Series:
                // Marked as unplayed, e.g. after a wrong click: no longer a reason to recommend anything,
                // and the movie itself can be recommended again.
                if (e.Item is Movie && TmdbId(e.Item) is { } id)
                {
                    lock (_lock)
                    {
                        var record = Load(e.UserId);
                        if (record.Seen.Remove(Key(id)))
                        {
                            Save(e.UserId, record);
                        }
                    }
                }

                Schedule(e.UserId);
                break;
            case UserDataSaveReason.UpdateUserRating when e.Item is not Episode:
                // Favorite, thumbs up or down, set or removed.
                Schedule(e.UserId);
                break;
        }
    }

    private void OnSeen(Guid userId, BaseItem item)
    {
        try
        {
            var series = (item as Episode)?.Series;
            var seenId = TmdbId(series ?? item);
            var counts = item is Movie || EpisodeCounts(userId, (Episode)item);
            var due = false;
            lock (_lock)
            {
                var record = Load(userId);
                var changed = seenId is { } id && record.Seen.Add(Key(id));
                if (counts)
                {
                    record.SeenSinceCalculation++;
                    due = record.SeenSinceCalculation >= Math.Max(1, Config.RecommendationsEvery);
                    changed = true;
                }

                if (changed)
                {
                    Save(userId, record);
                }
            }

            if (due)
            {
                Schedule(userId);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Jellyseerr Requester: could not take {Name} into account for recommendations", item.Name);
        }
    }

    // Whether this episode completes what the administrator chose to count: the episode, its season or the whole show.
    private bool EpisodeCounts(Guid userId, Episode episode)
    {
        Guid parent;
        switch (Config.RecommendationsTvUnit)
        {
            case "season":
                parent = episode.SeasonId;
                break;
            case "series":
                parent = episode.SeriesId;
                break;
            default:
                return true;
        }

        if (parent == Guid.Empty || _userManager.GetUserById(userId) is not { } user)
        {
            return false;
        }

        // Missing and upcoming episodes (virtual) can't be watched; specials aren't needed to finish a show.
        return _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            AncestorIds = new[] { parent },
            Recursive = true,
            IsPlayed = false,
            IsVirtualItem = false,
            DtoOptions = new DtoOptions(false)
        }).OfType<Episode>().All(e => e.ParentIndexNumber == 0 && episode.ParentIndexNumber != 0);
    }

    private void Schedule(Guid userId)
    {
        CancellationTokenSource cts;
        lock (_lock)
        {
            if (_scheduled.Remove(userId, out var previous))
            {
                previous.Cancel();
            }

            cts = CancellationTokenSource.CreateLinkedTokenSource(_stopping.Token);
            _scheduled[userId] = cts;
        }

        _ = RunAsync();

        async Task RunAsync()
        {
            try
            {
                await Task.Delay(Settle, cts.Token).ConfigureAwait(false);

                // One that started before this event wouldn't include it: let it finish, then calculate again.
                await Running(userId).ConfigureAwait(false);
                cts.Token.ThrowIfCancellationRequested();
                await RecalculateAsync(userId).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // A newer event took over, or Jellyfin is stopping.
            }
            finally
            {
                lock (_lock)
                {
                    if (_scheduled.TryGetValue(userId, out var current) && current == cts)
                    {
                        _scheduled.Remove(userId);
                    }
                }

                cts.Dispose();
            }
        }
    }

    private Task Running(Guid userId)
    {
        lock (_lock)
        {
            return _running.TryGetValue(userId, out var task) ? task : Task.CompletedTask;
        }
    }

    // ------------------------------------------------------------------ calculation

    // Never throws. Concurrent calls for a user share one calculation.
    private Task RecalculateAsync(Guid userId)
    {
        lock (_lock)
        {
            if (_running.TryGetValue(userId, out var running))
            {
                return running;
            }

            _lastAttempt[userId] = DateTime.UtcNow;
            var task = Task.Run(() => CalculateAsync(userId, _stopping.Token));
            _running[userId] = task;
            return task;
        }
    }

    private async Task CalculateAsync(Guid userId, CancellationToken cancellationToken)
    {
        try
        {
            // Users take turns, to go easy on Jellyseerr.
            await _oneAtATime.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                await CalculateCoreAsync(userId, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _oneAtATime.Release();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Jellyfin is stopping.
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Jellyseerr Requester: could not calculate recommendations");
        }
        finally
        {
            lock (_lock)
            {
                _running.Remove(userId);
            }
        }
    }

    private async Task CalculateCoreAsync(Guid userId, CancellationToken cancellationToken)
    {
        if (_userManager.GetUserById(userId) is not { } user)
        {
            return;
        }

        int seenBefore;
        lock (_lock)
        {
            seenBefore = Load(userId).SeenSinceCalculation;
        }

        var seeds = FindSeeds(user);
        var related = await Task.WhenAll(seeds.Select(async s => (Seed: s, Related: await GetRelatedAsync(s.Id, cancellationToken).ConfigureAwait(false)))).ConfigureAwait(false);
        var usable = related.Where(r => r.Related is not null).Select(r => (r.Seed, r.Related!)).ToList();
        if (seeds.Count > 0 && usable.Count == 0)
        {
            _logger.LogWarning("Jellyseerr Requester: Jellyseerr gave no answer for any title {User} watched or liked; keeping the previous recommendations", user.Username);
            return;
        }

        HashSet<string> seen;
        lock (_lock)
        {
            seen = Load(userId).Seen.Concat(seeds.Select(s => Key(s.Id))).ToHashSet();
        }

        var ranked = RecommendationScorer.Rank(usable, id => seen.Contains(Key(id)) || IsKnownInLibrary(user, id), MaxStored);
        lock (_lock)
        {
            var old = Load(userId);
            var record = new UserRecommendations
            {
                CalculatedAt = DateTime.UtcNow,

                // Titles seen while this was running still count towards the next one.
                SeenSinceCalculation = Math.Max(0, old.SeenSinceCalculation - seenBefore),
                Seen = old.Seen.Concat(seeds.Select(s => Key(s.Id))).ToHashSet(),
                Taste = RecommendationScorer.Taste(usable),
                Titles = ranked.Select(r => new RecommendedTitle
                {
                    MediaType = r.Item.MediaType,
                    TmdbId = r.Item.Id,
                    Title = r.Item.Title,
                    Because = r.Because.Name,
                    BecauseLiked = r.Because.Liked
                }).ToList()
            };
            _users[userId] = record;
            Save(userId, record);
        }

        _logger.LogInformation("Jellyseerr Requester: {Count} recommendations for {User}, from {Seeds} titles watched or liked", ranked.Count, user.Username, usable.Count);
    }

    // The titles that say most about the user's taste now: liked ones, and recently watched ones.
    private List<Seed> FindSeeds(User user)
    {
        var now = DateTime.UtcNow;
        var titles = new Dictionary<VirtualId, (BaseItem Item, DateTime? LastPlayed, int? Episodes)>();

        foreach (var movie in Query(BaseItemKind.Movie, 100, q => q.IsPlayed = true))
        {
            if (TmdbId(movie) is { } id)
            {
                titles.TryAdd(id, (movie, _userData.GetUserData(user, movie)?.LastPlayedDate, null));
            }
        }

        var episodes = Query(BaseItemKind.Episode, 500, q => q.IsPlayed = true).OfType<Episode>().ToLookup(e => e.SeriesId);
        var seriesIds = episodes.Select(g => g.Key).Where(id => id != Guid.Empty).ToArray();
        foreach (var series in seriesIds.Length == 0 ? Array.Empty<BaseItem>() : Query(BaseItemKind.Series, seriesIds.Length, q => q.ItemIds = seriesIds))
        {
            if (TmdbId(series) is { } id)
            {
                var watched = episodes[series.Id];
                titles.TryAdd(id, (series, watched.Max(e => _userData.GetUserData(user, e)?.LastPlayedDate), watched.Count()));
            }
        }

        foreach (var kind in new[] { BaseItemKind.Movie, BaseItemKind.Series })
        {
            foreach (var item in Query(kind, 100, q => q.IsFavorite = true).Concat(Query(kind, 100, q => q.IsLiked = true)))
            {
                if (TmdbId(item) is { } id)
                {
                    titles.TryAdd(id, (item, null, null));
                }
            }
        }

        return titles
            .Select(t => (t.Key, t.Value, Data: _userData.GetUserData(user, t.Value.Item)))
            .Where(t => t.Data?.Likes != false)
            .Select(t =>
            {
                var liked = t.Data is { IsFavorite: true } or { Likes: true };
                return new Seed(t.Key, t.Value.Item.Name, liked, RecommendationScorer.SeedWeight(liked, t.Value.LastPlayed, t.Value.Episodes, now));
            })
            .OrderByDescending(s => s.Weight)
            .Take(MaxSeeds)
            .ToList();

        IReadOnlyList<BaseItem> Query(BaseItemKind kind, int limit, Action<InternalItemsQuery> filter)
        {
            var query = new InternalItemsQuery(user)
            {
                IncludeItemTypes = new[] { kind },
                Recursive = true,
                Limit = limit,
                OrderBy = new[] { (ItemSortBy.DatePlayed, SortOrder.Descending) },
                DtoOptions = WithUserData()
            };
            filter(query);
            return _libraryManager.GetItemList(query);
        }
    }

    private bool IsKnownInLibrary(User user, VirtualId id)
        => _libraryManager.GetItemList(new InternalItemsQuery
        {
            IncludeItemTypes = new[] { id.Kind == VirtualKind.Movie ? BaseItemKind.Movie : BaseItemKind.Series },
            HasAnyProviderId = new Dictionary<string, string> { [MetadataProvider.Tmdb.ToString()] = id.TmdbId.ToString(CultureInfo.InvariantCulture) },
            Recursive = true,
            DtoOptions = WithUserData()
        }).Any(item => IsKnown(user, item));

    private bool IsKnown(User user, BaseItem item)
    {
        var data = _userData.GetUserData(user, item);
        if (data is { IsFavorite: true } or { Likes: not null } or { Played: true })
        {
            return true;
        }

        // Jellyfin keeps the played state on episodes: a started show is known too.
        return item is Series && _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = new[] { BaseItemKind.Episode },
            AncestorIds = new[] { item.Id },
            Recursive = true,
            IsPlayed = true,
            Limit = 1,
            DtoOptions = new DtoOptions(false)
        }).Count > 0;
    }

    // Null when Jellyseerr doesn't answer, or doesn't know the title.
    private async Task<Related?> GetRelatedAsync(VirtualId id, CancellationToken cancellationToken)
    {
        if (_related.TryGetValue(id, out var cached) && cached.Expiry > DateTime.UtcNow)
        {
            return cached.Related;
        }

        try
        {
            var details = id.Kind == VirtualKind.Movie
                ? _client.GetMovieAsync(id.TmdbId, cancellationToken)
                : _client.GetTvAsync(id.TmdbId, cancellationToken);
            var recommended = _client.GetRelatedAsync(id.MediaType, id.TmdbId, "recommendations", cancellationToken);
            var similar = _client.GetRelatedAsync(id.MediaType, id.TmdbId, "similar", cancellationToken);
            await Task.WhenAll(details, recommended, similar).ConfigureAwait(false);

            var result = new Related(
                JellyseerrMapper.GenreIds(details.Result),
                ToItems(recommended.Result, id.MediaType),
                ToItems(similar.Result, id.MediaType));

            if (_related.Count > 500)
            {
                foreach (var old in _related.OrderBy(kv => kv.Value.Expiry).Take(100).ToList())
                {
                    _related.TryRemove(old.Key, out _);
                }
            }

            _related[id] = (DateTime.UtcNow + RelatedCacheDuration, result);
            return result;
        }
        catch (JellyseerrException ex)
        {
            _logger.LogDebug("Jellyseerr Requester: nothing related to {Type} {TmdbId}: {Message}", id.MediaType, id.TmdbId, ex.Message);
            return null;
        }
    }

    private static List<SearchItemDto> ToItems(JsonNode? raw, string mediaType)
        => (raw?["results"] as JsonArray ?? new JsonArray())
            .Select(n => JellyseerrMapper.ToSearchItem(n, mediaType))
            .OfType<SearchItemDto>()
            .Where(i => i.Status != (int)MediaStatus.Blacklisted)
            .ToList();

    private static VirtualId? TmdbId(BaseItem item)
        => int.TryParse(item.GetProviderId(MetadataProvider.Tmdb), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && id > 0
            ? new VirtualId(item is Movie ? VirtualKind.Movie : VirtualKind.Series, id)
            : null;

    private static string Key(VirtualId id) => id.MediaType + ":" + id.TmdbId.ToString(CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ storage: one small file per user

    private static string StorePath(Guid userId)
        => Path.Combine(Plugin.Instance?.DataFolderPath ?? Path.GetTempPath(), "recommendations", userId.ToString("N") + ".json");

    // Callers hold _lock.
    private UserRecommendations Load(Guid userId)
    {
        if (_users.TryGetValue(userId, out var record))
        {
            return record;
        }

        var path = StorePath(userId);
        try
        {
            record = File.Exists(path) ? JsonSerializer.Deserialize<UserRecommendations>(File.ReadAllText(path)) : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Jellyseerr Requester: could not read {Path}", path);
        }

        return _users[userId] = record ?? new UserRecommendations();
    }

    // Callers hold _lock.
    private void Save(Guid userId, UserRecommendations record)
    {
        var path = StorePath(userId);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // Written aside first, so a crash can't leave half a file.
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(record));
            File.Move(path + ".tmp", path, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Jellyseerr Requester: could not write {Path}", path);
        }
    }

    /// <summary>
    /// What's stored for a user.
    /// </summary>
    public sealed class UserRecommendations
    {
        /// <summary>Gets or sets when the titles were calculated.</summary>
        public DateTime CalculatedAt { get; set; }

        /// <summary>Gets or sets how many titles the user has seen since.</summary>
        public int SeenSinceCalculation { get; set; }

        /// <summary>Gets or sets what the user has seen ("movie:603"), so it isn't recommended after it left the library.</summary>
        public HashSet<string> Seen { get; set; } = new();

        /// <summary>Gets or sets the genres the user watches and likes most, 1 for the strongest.</summary>
        public Dictionary<int, double>? Taste { get; set; }

        /// <summary>Gets or sets the recommended titles, best first.</summary>
        public List<RecommendedTitle> Titles { get; set; } = new();
    }

    /// <summary>
    /// A recommended title.
    /// </summary>
    public sealed class RecommendedTitle
    {
        /// <summary>Gets or sets "movie" or "tv".</summary>
        public string MediaType { get; set; } = "movie";

        /// <summary>Gets or sets the TMDB id.</summary>
        public int TmdbId { get; set; }

        /// <summary>Gets or sets the title.</summary>
        public string Title { get; set; } = string.Empty;

        /// <summary>Gets or sets the watched or liked title that counted most.</summary>
        public string Because { get; set; } = string.Empty;

        /// <summary>Gets or sets a value indicating whether <see cref="Because"/> was liked, rather than only watched.</summary>
        public bool BecauseLiked { get; set; }
    }
}
