using System;
using System.Collections.Generic;
using System.Net.Mime;
using System.Threading;
using System.Threading.Tasks;
using Jellyfin.Plugin.JellyseerrRequester.Configuration;
using Jellyfin.Plugin.JellyseerrRequester.Jellyseerr;
using Jellyfin.Plugin.JellyseerrRequester.Localization;
using Jellyfin.Plugin.JellyseerrRequester.Recommendations;
using Jellyfin.Plugin.JellyseerrRequester.Virtual;
using MediaBrowser.Controller.Library;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Jellyfin.Plugin.JellyseerrRequester.Api;

/// <summary>
/// Endpoints used by the web client script and the configuration page.
/// </summary>
[ApiController]
[Route("JellyseerrRequester")]
public class JellyseerrRequesterController : ControllerBase
{
    private const string ElevationPolicy = "RequiresElevation";

    private readonly JellyseerrClient _client;
    private readonly RequesterService _service;
    private readonly RecommendationService _recommendations;
    private readonly IUserManager _userManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="JellyseerrRequesterController"/> class.
    /// </summary>
    /// <param name="client">Jellyseerr client.</param>
    /// <param name="service">Requester service.</param>
    /// <param name="recommendations">Recommendation service.</param>
    /// <param name="userManager">User manager.</param>
    public JellyseerrRequesterController(JellyseerrClient client, RequesterService service, RecommendationService recommendations, IUserManager userManager)
    {
        _client = client;
        _service = service;
        _recommendations = recommendations;
        _userManager = userManager;
    }

    private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

    /// <summary>
    /// Serves the web client script injected into Jellyfin's index.html.
    /// </summary>
    /// <returns>JavaScript.</returns>
    [HttpGet("ClientScript")]
    [AllowAnonymous]
    [Produces("application/javascript")]
    public ActionResult GetClientScript()
    {
        var stream = typeof(Plugin).Assembly.GetManifestResourceStream(typeof(Plugin).Namespace + ".Web.jellyseerr-requester.js");
        if (stream is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "no-cache";
        return File(stream, "application/javascript; charset=utf-8");
    }

    /// <summary>
    /// Returns client settings and whether the current user can request.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Client configuration.</returns>
    [HttpGet("Config")]
    [Authorize]
    public async Task<ActionResult<ClientConfigDto>> GetClientConfig(CancellationToken cancellationToken)
    {
        var config = Config;
        var dto = new ClientConfigDto
        {
            Configured = JellyseerrClient.IsConfigured,
            Enable4K = config.Enable4K,
            RequestButton = config.InjectClientScript,
            DiscoverRows = config.ShowDiscoverRows,
            DownloadsRow = config.ShowDownloadsRow,
            RecommendationsRow = config.ShowRecommendationsRow,
            SeasonalRows = config.ShowSeasonalRows,
            DownloadsRefreshSeconds = (int)config.DownloadsRefreshInterval().TotalSeconds,
            PublicUrl = (string.IsNullOrWhiteSpace(config.PublicJellyseerrUrl) ? config.JellyseerrUrl : config.PublicJellyseerrUrl).TrimEnd('/')
        };

        if (!dto.Configured)
        {
            dto.Reason = Localizer.T("Jellyseerr is not configured.");
            return dto;
        }

        if (RequesterService.IsDisabledFor(User))
        {
            // Turned off for this user: the web script adds nothing.
            dto.RequestButton = false;
            dto.DiscoverRows = false;
            dto.DownloadsRow = false;
            dto.RecommendationsRow = false;
            dto.SeasonalRows = false;
            dto.Reason = RequesterService.DisabledMessage;
            return dto;
        }

        try
        {
            var user = await _service.ResolveUserAsync(User, cancellationToken).ConfigureAwait(false);
            dto.CanRequest = true;
            dto.JellyseerrUser = user?.DisplayName;
        }
        catch (JellyseerrException ex)
        {
            dto.Reason = ex.Message;
        }

        dto.CanRemove = await _service.CanRemoveAsync(User, cancellationToken).ConfigureAwait(false);
        dto.ChildMaxAge = RequesterService.ChildMaxAgeFor(User);

        // Known once the user lookup above has talked to the server.
        dto.ServerName = JellyseerrClient.ServerName;
        return dto;
    }

    /// <summary>
    /// Gets a movie or series with its current status.
    /// </summary>
    /// <param name="mediaType">"movie" or "tv".</param>
    /// <param name="tmdbId">TMDB id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="live">Whether to wait for the latest download progress.</param>
    /// <returns>The title.</returns>
    [HttpGet("Title/{mediaType}/{tmdbId:int}")]
    [Authorize]
    public Task<ActionResult<SearchItemDto>> GetTitle([FromRoute] string mediaType, [FromRoute] int tmdbId, CancellationToken cancellationToken, [FromQuery] bool live = false)
        => Run(async () =>
        {
            RequesterService.EnsureEnabledFor(User);
            var id = ToVirtualId(mediaType, tmdbId);
            var title = live ? _service.GetLiveTitleAsync(id, cancellationToken) : _service.GetTitleAsync(id, cancellationToken);
            var item = (await title.ConfigureAwait(false)).Item;
            return item.ForUser(RequesterService.ChildBlockReason(User, item));
        });

    /// <summary>
    /// Gets a home page row: trending titles, popular movies or popular shows.
    /// </summary>
    /// <param name="list">"trending", "movies" or "tv".</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The row.</returns>
    [HttpGet("Discover/{list}")]
    [Authorize]
    public Task<ActionResult<DiscoverResponseDto>> GetDiscover([FromRoute] string list, CancellationToken cancellationToken)
        => Run(() =>
        {
            RequesterService.EnsureEnabledFor(User);
            return _service.DiscoverAsync(User, list, cancellationToken);
        });

    /// <summary>
    /// Gets the current user's recommendations, based on what they watched and liked.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The row.</returns>
    [HttpGet("Recommendations")]
    [Authorize]
    public Task<ActionResult<DiscoverResponseDto>> GetRecommendations(CancellationToken cancellationToken)
        => Run(() => _service.RecommendationsAsync(User, cancellationToken));

    /// <summary>
    /// Gets the rows for the time of year (Christmas, Valentine's Day…), none outside these periods.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The rows on today's date.</returns>
    [HttpGet("Seasonal")]
    [Authorize]
    public Task<ActionResult<List<SeasonalRowDto>>> GetSeasonal(CancellationToken cancellationToken)
        => Run(() => _service.SeasonalAsync(User, cancellationToken));

    /// <summary>
    /// Gets the titles being downloaded, with their progress; stalled ones first.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="live">Whether to wait for the latest progress.</param>
    /// <returns>The Downloads row.</returns>
    [HttpGet("Downloads")]
    [Authorize]
    public Task<ActionResult<DiscoverResponseDto>> GetDownloads(CancellationToken cancellationToken, [FromQuery] bool live = false)
        => Run(() => _service.DownloadsAsync(User, live, cancellationToken));

    /// <summary>
    /// Removes a title that is being downloaded (e.g. a stalled download), so it can be requested again.
    /// Needs Jellyfin admin, or the Manage Requests permission in Jellyseerr.
    /// </summary>
    /// <param name="body">What to remove.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result message.</returns>
    [HttpPost("Remove")]
    [Authorize]
    [Consumes(MediaTypeNames.Application.Json)]
    public Task<ActionResult<MessageDto>> Remove([FromBody] RemoveDto body, CancellationToken cancellationToken)
        => Run(() => _service.RemoveAsync(User, body.MediaType, body.TmdbId, cancellationToken));

    /// <summary>
    /// Gets TV seasons and their status for the season picker.
    /// </summary>
    /// <param name="tmdbId">TMDB id.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>TV details.</returns>
    [HttpGet("Tv/{tmdbId:int}")]
    [Authorize]
    public Task<ActionResult<TvDetailsDto>> GetTv([FromRoute] int tmdbId, CancellationToken cancellationToken)
        => Run(async () =>
        {
            RequesterService.EnsureEnabledFor(User);
            return (await _service.GetTitleAsync(new VirtualId(VirtualKind.Series, tmdbId), cancellationToken).ConfigureAwait(false)).Tv
                ?? throw new JellyseerrException(StatusCodes.Status404NotFound, Localizer.T("Series not found."));
        });

    /// <summary>
    /// Creates a request in Jellyseerr as the current user's linked Jellyseerr account.
    /// </summary>
    /// <param name="body">Request details.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result message.</returns>
    [HttpPost("Request")]
    [Authorize]
    [Consumes(MediaTypeNames.Application.Json)]
    public Task<ActionResult<MessageDto>> CreateRequest([FromBody] CreateRequestDto body, CancellationToken cancellationToken)
        => Run(() => _service.RequestAsync(User, body, cancellationToken));

    /// <summary>
    /// Tests a Jellyseerr URL and API key (admin only).
    /// </summary>
    /// <param name="body">Connection details.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Server version and API key owner.</returns>
    [HttpPost("TestConnection")]
    [Authorize(Policy = ElevationPolicy)]
    [Consumes(MediaTypeNames.Application.Json)]
    public Task<ActionResult<MessageDto>> TestConnection([FromBody] TestConnectionDto body, CancellationToken cancellationToken)
        => Run(async () =>
        {
            var (version, user) = await _client.TestConnectionAsync(body.Url, body.ApiKey, cancellationToken).ConfigureAwait(false);
            return new MessageDto { Message = Localizer.T("Connected to {0} {1} as {2}.", JellyseerrClient.ServerNameFor(version), version, user) };
        });

    /// <summary>
    /// Calculates a user's recommendations again now (admin only).
    /// </summary>
    /// <param name="userId">Jellyfin user id.</param>
    /// <returns>What came out of it.</returns>
    [HttpPost("Recommendations/{userId}/Recalculate")]
    [Authorize(Policy = ElevationPolicy)]
    public Task<ActionResult<MessageDto>> RecalculateRecommendations([FromRoute] Guid userId)
        => Run(async () =>
        {
            var user = _userManager.GetUserById(userId) ?? throw new JellyseerrException(StatusCodes.Status404NotFound, Localizer.T("User not found."));
            if (!JellyseerrClient.IsConfigured)
            {
                throw new JellyseerrException(StatusCodes.Status503ServiceUnavailable, Localizer.T("Jellyseerr is not configured. Set the URL and API key in the plugin settings."));
            }

            var (calculated, count) = await _recommendations.RecalculateNowAsync(userId).ConfigureAwait(false);
            if (!calculated)
            {
                throw new JellyseerrException(StatusCodes.Status502BadGateway, Localizer.T("Could not calculate the recommendations of {0}; the previous ones are kept. The Jellyfin log says why.", user.Username));
            }

            return new MessageDto { Message = Localizer.T("{0} recommendations for {1}.", count, user.Username) };
        });

    private static VirtualId ToVirtualId(string mediaType, int tmdbId) => mediaType switch
    {
        "movie" => new VirtualId(VirtualKind.Movie, tmdbId),
        "tv" => new VirtualId(VirtualKind.Series, tmdbId),
        _ => throw new JellyseerrException(StatusCodes.Status400BadRequest, Localizer.T("Invalid media type."))
    };

    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (HttpContext.RequestAborted.IsCancellationRequested)
        {
            // The user left the page during a refresh: nobody reads the answer, and it's not an error to log.
            return StatusCode(StatusCodes.Status499ClientClosedRequest);
        }
        catch (JellyseerrException ex)
        {
            // Never forward a 401 to the Jellyfin web client: it would look like the Jellyfin session expired.
            var status = ex.StatusCode == StatusCodes.Status401Unauthorized ? StatusCodes.Status502BadGateway : ex.StatusCode;
            var message = ex.StatusCode == StatusCodes.Status401Unauthorized
                ? Localizer.T("Jellyseerr rejected the API key. Check the plugin settings.")
                : ex.Message;
            return StatusCode(status, new { message });
        }
    }
}
