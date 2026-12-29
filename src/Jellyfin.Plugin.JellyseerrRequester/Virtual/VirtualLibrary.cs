using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Plugin.JellyseerrRequester.Api;
using Jellyfin.Plugin.JellyseerrRequester.Configuration;
using Jellyfin.Plugin.JellyseerrRequester.Jellyseerr;
using Jellyfin.Plugin.JellyseerrRequester.Localization;
using Jellyfin.Plugin.JellyseerrRequester.Recommendations;
using MediaBrowser.Controller;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyseerrRequester.Virtual;

/// <summary>
/// A "Jellyseerr" library for apps that can't show the home page rows of Jellyfin web (Swiftfin, Android TV…).
/// Apps list it with the other libraries and put its titles on their home page ("Latest Jellyseerr"). It holds a
/// folder for each row of Jellyfin web's home page: Downloads, the seasonal rows, Recommended for you, Trending,
/// Popular Movies and Popular TV Shows; browsing it without folders lists their titles together, in that order.
/// Seasonal lists (Christmas movies and shows…) are libraries of their own while they're on, so each gets its own row
/// on the apps' home page.
/// </summary>
public class VirtualLibrary
{
    /// <summary>The library itself.</summary>
    public const int Root = 1;

    private const int Downloads = 2;
    private const int Recommended = 3;
    private const int Trending = 4;
    private const int PopularMovies = 5;
    private const int PopularShows = 6;

    // Seasonal rows: this plus their place in the calendar.
    private const int SeasonalBase = 100;

    // How long a row may take; a slower one is left out this time.
    private static readonly TimeSpan RowWait = TimeSpan.FromSeconds(10);

    // Seasonal lists: how long the list of libraries waits to leave out empty ones, and how long their content may take
    // the first time (it's cached after that).
    private static readonly TimeSpan SeasonalListWait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SeasonalContentWait = TimeSpan.FromSeconds(40);

    // Clients that show Jellyfin web, which already has the rows on its home page.
    private static readonly string[] WebClients = { "Jellyfin Web", "Jellyfin Media Player", "Jellyfin Desktop", "Jellyfin Android" };

    private readonly RequesterService _service;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IDtoService _dtoService;
    private readonly IServerApplicationHost _host;
    private readonly PosterRenderer _posters;
    private readonly ILogger<VirtualLibrary> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="VirtualLibrary"/> class.
    /// </summary>
    /// <param name="service">Requester service.</param>
    /// <param name="libraryManager">Library manager.</param>
    /// <param name="userManager">User manager.</param>
    /// <param name="dtoService">DTO service.</param>
    /// <param name="host">Server host.</param>
    /// <param name="posters">Poster renderer.</param>
    /// <param name="logger">Logger.</param>
    public VirtualLibrary(RequesterService service, ILibraryManager libraryManager, IUserManager userManager, IDtoService dtoService, IServerApplicationHost host, PosterRenderer posters, ILogger<VirtualLibrary> logger)
    {
        _service = service;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _dtoService = dtoService;
        _host = host;
        _posters = posters;
        _logger = logger;
    }

    /// <summary>Gets the id of the library.</summary>
    public static VirtualId RootId { get; } = new(VirtualKind.Folder, Root);

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>
    /// Whether the library is listed for this request: on in the settings, and not in Jellyfin web, which has the
    /// rows on its home page.
    /// </summary>
    /// <param name="principal">Current user.</param>
    /// <returns>Whether to list it.</returns>
    public static bool IsListedFor(ClaimsPrincipal principal)
    {
        var client = principal.FindFirst("Jellyfin-Client")?.Value ?? string.Empty;
        return Config.ShowLibraryInApps && !WebClients.Any(w => client.Equals(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Gets the library as Jellyfin lists libraries.
    /// </summary>
    /// <returns>The library.</returns>
    public BaseItemDto RootDto() => LibraryDto(RootId, "Jellyseerr");

    /// <summary>
    /// Gets the seasonal lists of today (Christmas movies and shows…), each one a library of its own, so apps put it
    /// on their home page. Empty outside these periods.
    /// </summary>
    /// <param name="principal">Current user.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The libraries.</returns>
    public async Task<List<BaseItemDto>> SeasonalLibrariesAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        var today = SeasonalCalendar.On(DateOnly.FromDateTime(DateTime.Now));
        if (!Config.ShowSeasonalRows || today.Count == 0)
        {
            return new List<BaseItemDto>();
        }

        // Ready (cached): only the lists that have titles. Not yet: every list of today, so none is missing while
        // Jellyseerr is slow; their content keeps loading, and apps hide a home page row that ends up empty.
        var rows = await SeasonalRowsAsync(principal, SeasonalListWait, cancellationToken).ConfigureAwait(false);
        return rows is not null
            ? rows.Select(r => LibraryDto(new VirtualId(VirtualKind.Folder, r.Number), r.Title)).ToList()
            : today.Select(s => LibraryDto(new VirtualId(VirtualKind.Folder, SeasonalNumber(s)), Localizer.T(s.Title))).ToList();
    }

    /// <summary>
    /// Gets the library or one of its folders.
    /// </summary>
    /// <param name="principal">Current user.</param>
    /// <param name="id">Folder id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The folder.</returns>
    public async Task<BaseItemDto> GetFolderAsync(ClaimsPrincipal principal, VirtualId id, CancellationToken cancellationToken)
    {
        if (id.TmdbId == Root)
        {
            return RootDto();
        }

        if (IsSeasonal(id.TmdbId))
        {
            var season = SeasonOf(id.TmdbId) ?? throw new JellyseerrException(404, Localizer.T("Not found."));
            return LibraryDto(id, Localizer.T(season.Title));
        }

        var row = (await RowsAsync(principal, cancellationToken).ConfigureAwait(false)).FirstOrDefault(r => r.Number == id.TmdbId)
            ?? throw new JellyseerrException(404, Localizer.T("Not found."));
        return FolderDto(row);
    }

    /// <summary>
    /// Gets what's in the library or a folder, as <c>/Items?parentId=</c> asks for it.
    /// </summary>
    /// <param name="principal">Current user.</param>
    /// <param name="parent">The library or a folder.</param>
    /// <param name="query">The query's arguments.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A page of items.</returns>
    public async Task<QueryResult<BaseItemDto>> GetItemsAsync(ClaimsPrincipal principal, VirtualId parent, IDictionary<string, object?> query, CancellationToken cancellationToken)
    {
        if (IsSeasonal(parent.TmdbId))
        {
            var seasonal = await ToDtosAsync(principal, await SeasonalEntriesAsync(principal, parent.TmdbId, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
            return Page(Sort(Filter(seasonal, query), query), query);
        }

        var rows = await RowsAsync(principal, cancellationToken).ConfigureAwait(false);

        // The library browsed by folder: one per row.
        var recursive = query.TryGetValue("recursive", out var r) && r is true;
        if (parent.TmdbId == Root && !recursive)
        {
            var folders = rows.Select(FolderDto).ToList();
            return Page(folders, query);
        }

        var entries = parent.TmdbId == Root
            ? rows.SelectMany(row => row.Items)
            : rows.FirstOrDefault(row => row.Number == parent.TmdbId)?.Items ?? Enumerable.Empty<DiscoverItemDto>();
        var items = await ToDtosAsync(principal, entries, cancellationToken).ConfigureAwait(false);
        return Page(Sort(Filter(items, query), query), query);
    }

    /// <summary>
    /// Gets the titles apps put on their home page for the library ("Latest Jellyseerr"): those of every row, in turn.
    /// </summary>
    /// <param name="principal">Current user.</param>
    /// <param name="limit">How many.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The titles.</returns>
    /// <param name="library">The Jellyseerr library, or a seasonal one.</param>
    public async Task<List<BaseItemDto>> GetLatestAsync(ClaimsPrincipal principal, VirtualId library, int limit, CancellationToken cancellationToken)
    {
        var entries = IsSeasonal(library.TmdbId)
            ? await SeasonalEntriesAsync(principal, library.TmdbId, cancellationToken).ConfigureAwait(false)
            : (await RowsAsync(principal, cancellationToken).ConfigureAwait(false)).SelectMany(row => row.Items);
        var items = await ToDtosAsync(principal, entries, cancellationToken).ConfigureAwait(false);
        return items.Take(limit).ToList();
    }

    /// <summary>
    /// Gets the image of the library or a folder: the backdrop of its first title.
    /// </summary>
    /// <param name="principal">Current user.</param>
    /// <param name="id">Folder id.</param>
    /// <param name="width">Wanted width.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>A JPEG, or null.</returns>
    public async Task<byte[]?> GetImageAsync(ClaimsPrincipal principal, VirtualId id, int? width, CancellationToken cancellationToken)
    {
        var entries = IsSeasonal(id.TmdbId)
            ? await SeasonalEntriesAsync(principal, id.TmdbId, cancellationToken).ConfigureAwait(false)
            : id.TmdbId == Root
                ? (await RowsAsync(principal, cancellationToken).ConfigureAwait(false)).SelectMany(row => row.Items)
                : (await RowsAsync(principal, cancellationToken).ConfigureAwait(false)).FirstOrDefault(row => row.Number == id.TmdbId)?.Items ?? new List<DiscoverItemDto>();
        foreach (var entry in entries.Where(e => !e.InLibrary).Take(10))
        {
            var title = _service.PeekTitle(RequesterService.ToVirtualId(entry.MediaType, entry.TmdbId));
            if (title?.Item.BackdropPath is { Length: > 0 } backdrop)
            {
                return await _posters.GetBackdropAsync(backdrop, width, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the user data of a folder: never played, never a favorite.
    /// </summary>
    /// <param name="id">Folder id.</param>
    /// <returns>User data.</returns>
    public static UserItemDataDto EmptyUserData(VirtualId id) => new()
    {
        ItemId = id.ToGuid(),
        Key = id.ToGuid().ToString("N"),
        IsFavorite = false,
        Played = false
    };

    // The image changes with the rows: the tag says until when it's valid.
    private static string ImageTag() => "jsr-" + DateTime.UtcNow.ToString("yyyyMMddHH", CultureInfo.InvariantCulture);

    // Seasonal lists are libraries of their own, not folders of the Jellyseerr library.
    private static bool IsSeasonal(int number) => number >= SeasonalBase;

    private BaseItemDto LibraryDto(VirtualId id, string name) => new()
    {
        Id = id.ToGuid(),
        Name = name,
        SortName = name,
        ServerId = _host.SystemId,
        Type = BaseItemKind.CollectionFolder,

        // Movies and shows together, and apps put such libraries on their home page.
        CollectionType = CollectionType.homevideos,
        IsFolder = true,
        ImageTags = new Dictionary<ImageType, string> { [ImageType.Primary] = ImageTag() },
        PrimaryImageAspectRatio = 16.0 / 9.0,
        UserData = EmptyUserData(id)
    };

    private static int SeasonalNumber(Season season) => SeasonalBase + SeasonalCalendar.All.ToList().FindIndex(c => c.Key == season.Key);

    private static Season? SeasonOf(int number)
        => number - SeasonalBase is var index && index >= 0 && index < SeasonalCalendar.All.Count ? SeasonalCalendar.All[index] : null;

    // Today's seasonal rows with titles, or null when they aren't ready within `wait`. The calculation goes on
    // without the request (it's shared and cached), so a later request gets them.
    private async Task<List<Row>?> SeasonalRowsAsync(ClaimsPrincipal principal, TimeSpan wait, CancellationToken cancellationToken)
    {
        try
        {
            var task = _service.SeasonalAsync(principal, CancellationToken.None);
            if (await Task.WhenAny(task, Task.Delay(wait, cancellationToken)).ConfigureAwait(false) != task)
            {
                return null;
            }

            return (await task.ConfigureAwait(false))
                .Where(s => s.Results.Count > 0)
                .Select(s => new Row(SeasonalBase + SeasonalCalendar.All.ToList().FindIndex(c => c.Key == s.List), s.Title ?? s.List, s.Results))
                .ToList();
        }
        catch (Exception ex) when (ex is JellyseerrException or OperationCanceledException)
        {
            _logger.LogWarning("Jellyseerr Requester: no seasonal lists for the apps: {Message}", ex.Message);
            return new List<Row>();
        }
    }

    // The titles of one seasonal list, waiting longer than the list of libraries does: they're what's asked for.
    private async Task<List<DiscoverItemDto>> SeasonalEntriesAsync(ClaimsPrincipal principal, int number, CancellationToken cancellationToken)
    {
        var rows = await SeasonalRowsAsync(principal, SeasonalContentWait, cancellationToken).ConfigureAwait(false);
        if (rows is null)
        {
            _logger.LogWarning("Jellyseerr Requester: the seasonal list {Season} took more than {Seconds}s; it shows on the next refresh", SeasonOf(number)?.Key, SeasonalContentWait.TotalSeconds);
            return new List<DiscoverItemDto>();
        }

        var row = rows.FirstOrDefault(r => r.Number == number);
        if (row is null)
        {
            _logger.LogInformation("Jellyseerr Requester: the seasonal list {Season} has no titles today", SeasonOf(number)?.Key);
        }

        return row?.Items ?? new List<DiscoverItemDto>();
    }

    private BaseItemDto FolderDto(Row row) => new()
    {
        Id = new VirtualId(VirtualKind.Folder, row.Number).ToGuid(),
        Name = row.Title,
        SortName = row.Number.ToString("D4", CultureInfo.InvariantCulture),
        ServerId = _host.SystemId,
        Type = BaseItemKind.Folder,
        IsFolder = true,
        ParentId = RootId.ToGuid(),
        ChildCount = row.Items.Count,
        ImageTags = new Dictionary<ImageType, string> { [ImageType.Primary] = ImageTag() },
        PrimaryImageAspectRatio = 16.0 / 9.0,
        UserData = EmptyUserData(new VirtualId(VirtualKind.Folder, row.Number))
    };

    // The rows of Jellyfin web's home page that are on, in its order, without empty ones.
    private async Task<List<Row>> RowsAsync(ClaimsPrincipal principal, CancellationToken cancellationToken)
    {
        RequesterService.EnsureEnabledFor(principal);
        var config = Config;

        async Task<List<Row>> Get(Func<Task<List<Row>>> load, string what)
        {
            try
            {
                var task = load();
                if (await Task.WhenAny(task, Task.Delay(RowWait, cancellationToken)).ConfigureAwait(false) == task)
                {
                    return await task.ConfigureAwait(false);
                }

                _logger.LogDebug("Jellyseerr Requester: {Row} took too long for the Jellyseerr library", what);
            }
            catch (Exception ex) when (ex is JellyseerrException or OperationCanceledException)
            {
                _logger.LogDebug("Jellyseerr Requester: no {Row} in the Jellyseerr library: {Message}", what, ex.Message);
            }

            return new List<Row>();
        }

        async Task<List<Row>> One(int number, string title, Task<DiscoverResponseDto> row)
            => new() { new Row(number, Localizer.T(title), (await row.ConfigureAwait(false)).Results) };

        var loads = new List<Task<List<Row>>>();
        if (config.ShowDownloadsRow)
        {
            loads.Add(Get(() => One(Downloads, "Downloads", _service.DownloadsAsync(principal, false, cancellationToken)), "downloads"));
        }

        if (config.ShowRecommendationsRow)
        {
            loads.Add(Get(() => One(Recommended, "Recommended for you", _service.RecommendationsAsync(principal, cancellationToken)), "recommendations"));
        }

        if (config.ShowDiscoverRows)
        {
            loads.Add(Get(() => One(Trending, "Trending", _service.DiscoverAsync(principal, "trending", cancellationToken)), "trending"));
            loads.Add(Get(() => One(PopularMovies, "Popular Movies", _service.DiscoverAsync(principal, "movies", cancellationToken)), "popular movies"));
            loads.Add(Get(() => One(PopularShows, "Popular TV Shows", _service.DiscoverAsync(principal, "tv", cancellationToken)), "popular shows"));
        }

        var rows = (await Task.WhenAll(loads).ConfigureAwait(false)).SelectMany(r => r).Where(r => r.Items.Count > 0).ToList();

        // The Downloads row lists a title twice when it's downloaded in 4K too.
        return rows.Select(r => r with { Items = r.Items.GroupBy(i => i.ItemId).Select(g => g.First()).ToList() }).ToList();
    }

    // Library titles as Jellyfin gives them (they can be played), the others as Jellyseerr titles; each once.
    private async Task<List<BaseItemDto>> ToDtosAsync(ClaimsPrincipal principal, IEnumerable<DiscoverItemDto> entries, CancellationToken cancellationToken)
    {
        var user = Guid.TryParse(principal.FindFirst("Jellyfin-UserId")?.Value, out var userId) ? _userManager.GetUserById(userId) : null;
        var options = new DtoOptions(true);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dtos = new List<BaseItemDto>();
        foreach (var entry in entries)
        {
            if (!seen.Add(entry.ItemId))
            {
                continue;
            }

            try
            {
                if (entry.InLibrary)
                {
                    if (Guid.TryParse(entry.ItemId, out var itemId) && _libraryManager.GetItemById(itemId) is { } item && user is not null && item.IsVisible(user))
                    {
                        dtos.Add(_dtoService.GetBaseItemDto(item, options, user));
                    }

                    continue;
                }

                var id = RequesterService.ToVirtualId(entry.MediaType, entry.TmdbId);
                var title = _service.PeekTitle(id) ?? await _service.GetTitleAsync(id, cancellationToken).ConfigureAwait(false);
                dtos.Add(_service.ToDto(title.Item, title.Tv, RequesterService.ChildBlockReason(principal, title.Item)));
            }
            catch (JellyseerrException ex)
            {
                _logger.LogDebug("Jellyseerr Requester: skipping {Title} in the Jellyseerr library: {Message}", entry.Title, ex.Message);
            }
        }

        return dtos;
    }

    // What apps filter libraries by. Titles that aren't in the library are never played, resumed or favorites.
    private static IEnumerable<BaseItemDto> Filter(IEnumerable<BaseItemDto> items, IDictionary<string, object?> query)
    {
        var filters = query.TryGetValue("filters", out var f) && f is ItemFilter[] list ? list : Array.Empty<ItemFilter>();
        var favorites = filters.Contains(ItemFilter.IsFavorite) || filters.Contains(ItemFilter.IsFavoriteOrLikes) || (query.TryGetValue("isFavorite", out var fav) && fav is true);
        if (favorites)
        {
            items = items.Where(i => i.UserData?.IsFavorite == true);
        }

        if (filters.Contains(ItemFilter.IsPlayed))
        {
            items = items.Where(i => i.UserData?.Played == true);
        }

        if (filters.Contains(ItemFilter.IsResumable))
        {
            items = items.Where(i => i.UserData?.PlaybackPositionTicks > 0);
        }

        if (filters.Contains(ItemFilter.Likes) || filters.Contains(ItemFilter.Dislikes))
        {
            items = items.Where(i => i.UserData?.Likes is not null);
        }

        if (query.TryGetValue("includeItemTypes", out var t) && t is BaseItemKind[] { Length: > 0 } types
            && (types.Contains(BaseItemKind.Movie) || types.Contains(BaseItemKind.Series)))
        {
            items = items.Where(i => types.Contains(i.Type));
        }

        if (query.TryGetValue("searchTerm", out var s) && s is string { Length: > 0 } term)
        {
            var wanted = SearchMatcher.Normalize(term);
            items = items.Where(i => SearchMatcher.Normalize(i.Name).Contains(wanted, StringComparison.Ordinal));
        }

        if (query.TryGetValue("years", out var y) && y is int[] { Length: > 0 } years)
        {
            items = items.Where(i => i.ProductionYear is { } year && years.Contains(year));
        }

        if (query.TryGetValue("genres", out var g) && g is string[] { Length: > 0 } genres)
        {
            items = items.Where(i => i.Genres?.Any(x => genres.Contains(x, StringComparer.OrdinalIgnoreCase)) == true);
        }

        if (query.TryGetValue("nameStartsWith", out var n) && n is string { Length: > 0 } start)
        {
            items = items.Where(i => i.Name?.StartsWith(start, StringComparison.OrdinalIgnoreCase) == true);
        }

        return items;
    }

    // Apps sort by name unless told otherwise; the rows' order is better, so that's kept for the default.
    private static List<BaseItemDto> Sort(IEnumerable<BaseItemDto> items, IDictionary<string, object?> query)
    {
        var list = items.ToList();
        var by = query.TryGetValue("sortBy", out var s) && s is ItemSortBy[] sorts ? sorts.FirstOrDefault() : ItemSortBy.Default;
        var descending = query.TryGetValue("sortOrder", out var o) && o is Jellyfin.Database.Implementations.Enums.SortOrder[] orders && orders.FirstOrDefault() == Jellyfin.Database.Implementations.Enums.SortOrder.Descending;
        IEnumerable<BaseItemDto>? sorted = by switch
        {
            ItemSortBy.SortName or ItemSortBy.Name when descending => list.OrderByDescending(i => i.Name, StringComparer.CurrentCultureIgnoreCase),
            ItemSortBy.ProductionYear or ItemSortBy.PremiereDate => list.OrderBy(i => i.ProductionYear ?? 0),
            ItemSortBy.CommunityRating => list.OrderBy(i => i.CommunityRating ?? 0),
            ItemSortBy.Random => list.OrderBy(_ => Random.Shared.Next()),
            _ => null
        };

        if (sorted is null)
        {
            return list;
        }

        sorted = descending && by is not (ItemSortBy.SortName or ItemSortBy.Name or ItemSortBy.Random) ? sorted.Reverse() : sorted;
        return sorted.ToList();
    }

    private static QueryResult<BaseItemDto> Page(List<BaseItemDto> items, IDictionary<string, object?> query)
    {
        var start = query.TryGetValue("startIndex", out var s) && s is int i && i > 0 ? i : 0;
        var limit = query.TryGetValue("limit", out var l) && l is int n && n > 0 ? n : int.MaxValue;
        return new QueryResult<BaseItemDto>(start, items.Count, items.Skip(start).Take(limit).ToList());
    }

    private sealed record Row(int Number, string Title, List<DiscoverItemDto> Items);
}
