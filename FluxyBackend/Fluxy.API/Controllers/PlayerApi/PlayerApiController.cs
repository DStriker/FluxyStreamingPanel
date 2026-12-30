using Fluxy.API.Controllers.Support;
using Fluxy.API.Middleware;
using Fluxy.Core.PlayerApi.Interfaces;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.PlayerApi
{
    /// <summary>
    /// The public read-only Player API rooted at <c>/player_api/{playlist-id}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Anonymous, GET-only, guarded.</b> Every action declares its own
    /// <see cref="PublicApiEndpointAttribute"/> with access kind
    /// <see cref="PublicApiAccessKind.PlaylistId"/> and the neutral code
    /// <c>player_api_not_found</c>, so the shared guard answers every refusal with the same
    /// <c>404</c> envelope and no-store header. The base-info action alone passes
    /// <c>allowInactiveSubscription: true</c>, admitting a known expired/blocked subscription;
    /// every other action keeps the normal status gate. No write, CSRF or authenticated route is
    /// declared; other verbs reach the shared status-page envelope.
    /// </para>
    /// <para>
    /// <b>Plain JSON success, neutral envelope refusal.</b> A success is the Application-built
    /// JSON string served as <c>application/json; charset=utf-8</c> with
    /// <c>Cache-Control: no-store</c>. Content misses (<c>vod_info</c>, <c>series_info</c>,
    /// <c>epg</c>, <c>short_epg</c>) record one <c>UnknownId</c> failure through the shared
    /// best-effort recorder using the guard decision's resolved client address, then answer the
    /// neutral <c>404</c> envelope. The route intentionally has no <c>:guid</c> constraints, so
    /// malformed content or category identifiers reach the endpoint's own neutral answer.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("player_api")]
    public sealed class PlayerApiController : ControllerBase
    {
        /// <summary>The refusal code every inadmissible request answers with.</summary>
        public const string NotFoundCode = "player_api_not_found";

        /// <summary>The refusal sentence every inadmissible request answers with.</summary>
        public const string NotFoundMessage = "There is no player API data for this request.";

        /// <summary>The media type of every successful Player API answer.</summary>
        public const string JsonMediaType = "application/json; charset=utf-8";

        /// <summary>The description recorded for an endpoint-level content miss.</summary>
        public const string MissDescription = "The player API content was not found.";

        private readonly IPlayerApiService _service;
        private readonly IApiRequestFailureRecorder _recorder;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlayerApiController"/> class.
        /// </summary>
        /// <param name="service">Service that builds each response body.</param>
        /// <param name="recorder">Best-effort failure journal recorder.</param>
        public PlayerApiController(
            IPlayerApiService service,
            IApiRequestFailureRecorder recorder)
        {
            _service = service;
            _recorder = recorder;
        }

        /// <summary>Base info for one playlist id, including the inactive-subscription exception.</summary>
        [HttpGet("{playlistId}")]
        [PublicApiEndpoint(
            PublicApiAccessKind.PlaylistId,
            NotFoundCode,
            NotFoundMessage,
            allowInactiveSubscription: true)]
        public async Task<IActionResult> GetBaseInfo(
            [FromRoute] string playlistId,
            CancellationToken cancellationToken)
        {
            var json = await _service.GetBaseInfoJsonAsync(playlistId, cancellationToken);

            if (json is null)
            {
                Response.Headers.CacheControl = "no-store";
                return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }

            return Json(json);
        }

        /// <summary>Paginated visible running video streams.</summary>
        [HttpGet("{playlistId}/video_streams")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVideoStreams(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetVideoStreamsJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Paginated visible running video streams filtered by category id.</summary>
        [HttpGet("{playlistId}/video_streams/{categoryId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVideoStreamsByCategory(
            [FromRoute] string playlistId,
            [FromRoute] string categoryId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetVideoStreamsByCategoryJsonAsync(
                playlistId,
                categoryId,
                page,
                limit,
                cancellationToken));

        /// <summary>Paginated visible video stream categories.</summary>
        [HttpGet("{playlistId}/video_categories")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVideoCategories(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetVideoCategoriesJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Paginated visible running audio streams.</summary>
        [HttpGet("{playlistId}/audio_streams")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetAudioStreams(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetAudioStreamsJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Paginated visible running audio streams filtered by category id.</summary>
        [HttpGet("{playlistId}/audio_streams/{categoryId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetAudioStreamsByCategory(
            [FromRoute] string playlistId,
            [FromRoute] string categoryId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetAudioStreamsByCategoryJsonAsync(
                playlistId,
                categoryId,
                page,
                limit,
                cancellationToken));

        /// <summary>Paginated visible audio stream categories.</summary>
        [HttpGet("{playlistId}/audio_categories")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetAudioCategories(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetAudioCategoriesJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Paginated visible active on-demand items.</summary>
        [HttpGet("{playlistId}/vods")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVods(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetVodsJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Paginated visible active on-demand items filtered by category id.</summary>
        [HttpGet("{playlistId}/vods/{categoryId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVodsByCategory(
            [FromRoute] string playlistId,
            [FromRoute] string categoryId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetVodsByCategoryJsonAsync(
                playlistId,
                categoryId,
                page,
                limit,
                cancellationToken));

        /// <summary>Paginated visible on-demand categories.</summary>
        [HttpGet("{playlistId}/vod_categories")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVodCategories(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetVodCategoriesJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Info of one visible active on-demand item, or neutral 404.</summary>
        [HttpGet("{playlistId}/vod_info/{vodId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetVodInfo(
            [FromRoute] string playlistId,
            [FromRoute] string vodId,
            CancellationToken cancellationToken)
            => ContentOrNotFoundAsync(
                playlistId,
                _service.GetVodInfoJsonAsync(playlistId, vodId, cancellationToken),
                cancellationToken);

        /// <summary>Paginated visible active series.</summary>
        [HttpGet("{playlistId}/series")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetSeries(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetSeriesJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Paginated visible active series filtered by category id.</summary>
        [HttpGet("{playlistId}/series/{categoryId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetSeriesByCategory(
            [FromRoute] string playlistId,
            [FromRoute] string categoryId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetSeriesByCategoryJsonAsync(
                playlistId,
                categoryId,
                page,
                limit,
                cancellationToken));

        /// <summary>Paginated visible series categories.</summary>
        [HttpGet("{playlistId}/series_categories")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetSeriesCategories(
            [FromRoute] string playlistId,
            [FromQuery] string? page,
            [FromQuery] string? limit,
            CancellationToken cancellationToken)
            => JsonAsync(_service.GetSeriesCategoriesJsonAsync(playlistId, page, limit, cancellationToken));

        /// <summary>Info of one visible active series with episodes, or neutral 404.</summary>
        [HttpGet("{playlistId}/series_info/{seriesId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetSeriesInfo(
            [FromRoute] string playlistId,
            [FromRoute] string seriesId,
            CancellationToken cancellationToken)
            => ContentOrNotFoundAsync(
                playlistId,
                _service.GetSeriesInfoJsonAsync(playlistId, seriesId, cancellationToken),
                cancellationToken);

        /// <summary>Full programme guide array for one visible running video stream.</summary>
        [HttpGet("{playlistId}/epg/{videoStreamId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetEpg(
            [FromRoute] string playlistId,
            [FromRoute] string videoStreamId,
            CancellationToken cancellationToken)
            => ContentOrNotFoundAsync(
                playlistId,
                _service.GetEpgJsonAsync(playlistId, videoStreamId, cancellationToken),
                cancellationToken);

        /// <summary>Short programme window for one visible running video stream.</summary>
        [HttpGet("{playlistId}/short_epg/{videoStreamId}")]
        [PublicApiEndpoint(PublicApiAccessKind.PlaylistId, NotFoundCode, NotFoundMessage)]
        public Task<IActionResult> GetShortEpg(
            [FromRoute] string playlistId,
            [FromRoute] string videoStreamId,
            CancellationToken cancellationToken)
            => ContentOrNotFoundAsync(
                playlistId,
                _service.GetShortEpgJsonAsync(playlistId, videoStreamId, cancellationToken),
                cancellationToken);

        private async Task<IActionResult> JsonAsync(Task<string> pending)
        {
            var json = await pending;

            return Json(json);
        }

        private IActionResult Json(string json)
        {
            Response.Headers.CacheControl = "no-store";

            return Content(json, JsonMediaType);
        }

        private async Task<IActionResult> ContentOrNotFoundAsync(
            string playlistId,
            Task<string?> pending,
            CancellationToken cancellationToken)
        {
            var json = await pending;

            if (json is not null)
            {
                return Json(json);
            }

            var address = PublicApiGuardItems.DecisionOf(HttpContext)?.ClientAddress;

            if (string.IsNullOrWhiteSpace(address))
            {
                address = HttpContext.Connection.RemoteIpAddress?.ToString();
            }

            await _recorder.RecordAsync(
                new RecordApiRequestFailure
                {
                    Ip = string.IsNullOrWhiteSpace(address) ? "unknown" : address,
                    SubscriptionData = playlistId,
                    Reason = ApiRequestFailureReason.UnknownId,
                    Description = MissDescription
                },
                cancellationToken);

            Response.Headers.CacheControl = "no-store";

            return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
        }
    }
}
