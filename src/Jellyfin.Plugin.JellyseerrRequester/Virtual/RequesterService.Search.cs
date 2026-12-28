using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.JellyseerrRequester.Api;
using Jellyfin.Plugin.JellyseerrRequester.Jellyseerr;
using Jellyfin.Plugin.JellyseerrRequester.Localization;
using Microsoft.Extensions.Logging;

namespace Jellyfin.Plugin.JellyseerrRequester.Virtual;

/// <summary>
/// Search: Jellyseerr titles for Jellyfin's search results.
/// </summary>
public partial class RequesterService
{
    // Pages after the first are only waited for this long: the first matters most.
    private static readonly TimeSpan MorePagesWait = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Searches Jellyseerr. Results are cached briefly and concurrent identical searches share one call,
    /// because clients fire one search per item type for every keystroke.
    /// </summary>
    /// <param name="query">Query.</param>
    /// <returns>Titles to show, filtered by the configured availability rules, and the library items found.</returns>
    public Task<SearchResults> SearchAsync(string query)
    {
        query = string.Join(' ', query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var language = Localizer.ContentLanguage;
        var key = language + "\n" + query;
        var now = DateTime.UtcNow;
        if (_searchCache.TryGetValue(key, out var cached) && cached.Expiry > now && !cached.Task.IsFaulted)
        {
            return cached.Task;
        }

        var task = SearchUncachedAsync(query, language);
        _searchCache[key] = (now + SearchCacheDuration, task);

        if (_searchCache.Count > 500)
        {
            foreach (var old in _searchCache.Where(kv => kv.Value.Expiry < now).Select(kv => kv.Key).ToList())
            {
                _searchCache.TryRemove(old, out _);
            }
        }

        return task;
    }

    private async Task<SearchResults> SearchUncachedAsync(string query, string? language)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        // Enough pages for the configured number of movies and of shows.
        var pages = Math.Clamp(((Math.Clamp(Config.MaxResults, 1, 100) + 9) / 10) + 1, 1, MaxSearchPages);

        // "Dune 2021": TMDB finds nothing with the year, so the title is also searched alone, and that year's kept.
        var year = SearchMatcher.TrailingYear(query);
        var asTyped = SearchPagesAsync(query, pages, language, true, cts.Token);
        var withoutYear = year is { } y ? SearchPagesAsync(y.Title, 1, language, false, cts.Token) : null;

        var found = new List<SearchItemDto>();
        if (withoutYear is not null)
        {
            found.AddRange((await withoutYear.ConfigureAwait(false)).Where(i => int.TryParse(i.Year, out var v) && Math.Abs(v - year!.Value.Year) <= 1));
        }

        var typed = await asTyped.ConfigureAwait(false);
        found.AddRange(typed);

        // Nothing that looks like what was typed: perhaps a typo, or accents or punctuation TMDB doesn't get.
        if (found.Count == 0 || (withoutYear is null && !typed.Any(i => SearchMatcher.IsClose(query, i.Title) || SearchMatcher.IsClose(query, i.OriginalTitle))))
        {
            found.AddRange(await OtherSpellingsAsync(query, language, cts.Token).ConfigureAwait(false));
        }

        var hideAvailable = Config.HideAvailable;
        var results = new SearchResults();
        var seen = new HashSet<VirtualId>();
        foreach (var item in found)
        {
            if (!seen.Add(ToVirtualId(item)) || item.Status == (int)MediaStatus.Blacklisted)
            {
                continue;
            }

            // In the library, perhaps under another name than the one searched for ("Le Voyage de Chihiro" for
            // "Spirited Away"): Jellyfin's own search may not find it, so it's added to the results.
            if (FindInLibrary(item) is { } libraryId)
            {
                results.Library.Add(libraryId);
                continue;
            }

            if (hideAvailable && item.Status == (int)MediaStatus.Available)
            {
                continue;
            }

            results.Titles.Add(item);
            CacheListedTitle(item, language);
        }

        return results;
    }

    // Titles TMDB didn't find as typed: without accents and punctuation, and close titles for a typo.
    private async Task<List<SearchItemDto>> OtherSpellingsAsync(string query, string? language, CancellationToken cancellationToken)
    {
        var normalized = SearchMatcher.Normalize(query);
        var plain = normalized.Length >= 2 && !normalized.Equals(query, StringComparison.OrdinalIgnoreCase)
            ? SearchPagesAsync(normalized, 1, language, false, cancellationToken)
            : Task.FromResult(new List<SearchItemDto>());
        var typos = SearchMatcher.TypoQueries(query).Select(q => SearchPagesAsync(q, 1, language, false, cancellationToken)).ToList();

        var found = await plain.ConfigureAwait(false);
        var close = (await Task.WhenAll(typos).ConfigureAwait(false))
            .SelectMany(r => r)
            .Where(i => SearchMatcher.IsClose(query, i.Title) || SearchMatcher.IsClose(query, i.OriginalTitle))
            .ToList();

        _logger.LogDebug("Jellyseerr Requester: few results for \"{Query}\": {Plain} without accents or punctuation, {Close} close titles", query, found.Count, close.Count);
        return found.Concat(close).ToList();
    }

    // Movies and shows of a search, the first page and up to `pages` in all.
    private async Task<List<SearchItemDto>> SearchPagesAsync(string query, int pages, string? language, bool required, CancellationToken cancellationToken)
    {
        JsonNode? first;
        try
        {
            first = await _client.SearchAsync(query, 1, cancellationToken, language).ConfigureAwait(false);
        }
        catch (Exception ex) when (!required && ex is JellyseerrException or OperationCanceledException)
        {
            _logger.LogDebug("Jellyseerr Requester: search for \"{Query}\" failed: {Message}", query, ex.Message);
            return new List<SearchItemDto>();
        }

        var results = new List<JsonNode?> { first };
        var totalPages = first?["totalPages"]?.GetValue<int>() ?? 1;
        if (totalPages > 1 && pages > 1)
        {
            var more = Enumerable.Range(2, Math.Min(pages, totalPages) - 1).Select(async page =>
            {
                try
                {
                    return await _client.SearchAsync(query, page, cancellationToken, language).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is JellyseerrException or OperationCanceledException)
                {
                    _logger.LogDebug("Jellyseerr Requester: search page {Page} failed: {Message}", page, ex.Message);
                    return null;
                }
            }).ToList();

            await Task.WhenAny(Task.WhenAll(more), Task.Delay(MorePagesWait, CancellationToken.None)).ConfigureAwait(false);
            results.AddRange(more.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result));
        }

        return results
            .SelectMany(p => p?["results"]?.AsArray() ?? new JsonArray())
            .Select(node => JellyseerrMapper.ToSearchItem(node))
            .OfType<SearchItemDto>()
            .Where(i => i.Id > 0)
            .ToList();
    }

    /// <summary>
    /// What a search found in Jellyseerr.
    /// </summary>
    public sealed class SearchResults
    {
        /// <summary>Gets the movies and shows that aren't in the library, best first.</summary>
        public List<SearchItemDto> Titles { get; } = new();

        /// <summary>Gets the library movies and series that were found, best first.</summary>
        public List<Guid> Library { get; } = new();
    }
}
