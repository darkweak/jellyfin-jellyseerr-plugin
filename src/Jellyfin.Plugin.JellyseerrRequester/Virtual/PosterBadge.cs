using System;
using System.Globalization;
using System.Linq;
using Jellyfin.Plugin.JellyseerrRequester.Api;
using Jellyfin.Plugin.JellyseerrRequester.Jellyseerr;

namespace Jellyfin.Plugin.JellyseerrRequester.Virtual;

/// <summary>
/// What a poster badge says. The web script uses the same names, colors and icons (DOWNLOAD_STATES).
/// </summary>
public enum BadgeState
{
    /// <summary>Can be requested.</summary>
    Request,

    /// <summary>Some seasons are missing and can be requested.</summary>
    RequestMore,

    /// <summary>Waiting for approval.</summary>
    Requested,

    /// <summary>Being downloaded.</summary>
    Downloading,

    /// <summary>Waiting in the download client.</summary>
    Queued,

    /// <summary>Paused in the download client.</summary>
    Paused,

    /// <summary>Radarr/Sonarr is looking for a release.</summary>
    Searching,

    /// <summary>Downloaded, being imported.</summary>
    Importing,

    /// <summary>Not released yet.</summary>
    Unreleased,

    /// <summary>The download looks stuck: shown as not available yet.</summary>
    Stalled,

    /// <summary>In the library.</summary>
    Available
}

/// <summary>
/// Status badge drawn on a poster.
/// </summary>
/// <param name="State">State.</param>
/// <param name="Percent">Download progress in steps of 5, when known.</param>
public sealed record PosterBadge(BadgeState State, int? Percent = null)
{
    /// <summary>
    /// Gets a short text that identifies the badge, used in image tags.
    /// </summary>
    public string Tag => ((int)State).ToString(CultureInfo.InvariantCulture) + (Percent is { } p ? "p" + p.ToString(CultureInfo.InvariantCulture) : string.Empty);

    /// <summary>
    /// Gets the badge of a movie or show.
    /// </summary>
    /// <param name="item">Title.</param>
    /// <param name="tv">TV details, if loaded.</param>
    /// <returns>The badge, or null for none.</returns>
    public static PosterBadge? For(SearchItemDto item, TvDetailsDto? tv) => For(RequesterService.EffectiveStatus(item, tv), item.Download);

    /// <summary>
    /// Gets the badge of a season. Jellyseerr reports downloads per show, so their progress is only shown
    /// on a season when it's the only one being downloaded.
    /// </summary>
    /// <param name="series">Series.</param>
    /// <param name="tv">TV details, if loaded.</param>
    /// <param name="season">Season.</param>
    /// <returns>The badge, or null for none.</returns>
    public static PosterBadge? ForSeason(SearchItemDto series, TvDetailsDto? tv, SeasonDto season)
    {
        var only = season.Status == (int)MediaStatus.Processing && tv?.Seasons.Count(s => s.Status == (int)MediaStatus.Processing) == 1;
        return For(season.Status, only ? series.Download : null);
    }

    private static PosterBadge? For(int status, DownloadDto? download)
    {
        if (download is not null)
        {
            // Steps of 5: each change makes apps load the poster again.
            int? percent = download.Progress is { } p ? (int)Math.Floor(p * 20) * 5 : null;
            var state = download.Stale ? BadgeState.Stalled : download.State switch
            {
                "queued" => BadgeState.Queued,
                "paused" => BadgeState.Paused,
                "importing" => BadgeState.Importing,
                "waiting" => BadgeState.Unreleased,
                "missing" => BadgeState.Searching,
                _ => BadgeState.Downloading
            };

            // With nothing in the queue, that more seasons can be requested is more useful to know.
            if (status != (int)MediaStatus.PartiallyAvailable || state is not (BadgeState.Unreleased or BadgeState.Searching))
            {
                return new PosterBadge(state, state is BadgeState.Downloading or BadgeState.Paused or BadgeState.Stalled ? percent : null);
            }
        }

        return status switch
        {
            (int)MediaStatus.Unknown or (int)MediaStatus.Deleted => new PosterBadge(BadgeState.Request),
            (int)MediaStatus.Pending => new PosterBadge(BadgeState.Requested),
            (int)MediaStatus.Processing => new PosterBadge(BadgeState.Downloading),
            (int)MediaStatus.PartiallyAvailable => new PosterBadge(BadgeState.RequestMore),
            (int)MediaStatus.Available => new PosterBadge(BadgeState.Available),
            _ => null
        };
    }
}
