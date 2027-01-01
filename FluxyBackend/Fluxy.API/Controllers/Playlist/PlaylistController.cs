using Fluxy.API.Controllers.Support;
using Fluxy.API.Middleware;
using Fluxy.Application.Playlists.Utils;
using Fluxy.Application.PublicAccess.Utils;
using Fluxy.Core.Playlists.Interfaces;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Options;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace Fluxy.API.Controllers.Playlist
{
    /// <summary>
    /// The public playlist download endpoint rooted at <c>/playlist/{playlist-id}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Anonymous, GET-only, guarded.</b> The controller declares
    /// <see cref="PublicApiEndpointAttribute"/> with access kind
    /// <see cref="PublicApiAccessKind.PlaylistId"/> and the neutral code <c>playlist_not_found</c>,
    /// so the shared P0 guard runs before this action and the cache, and answers every refusal
    /// (unknown, expired, blocked, blacklisted, missing user agent, throttled, flag-denied) with
    /// the same <c>404</c> envelope and no-store header. No write, CSRF or authenticated route is
    /// declared; other verbs reach the shared status-page envelope.
    /// </para>
    /// <para>
    /// <b>Attachment success, neutral envelope refusal.</b> A success is the rendered playlist
    /// body with the catalog media type, an attachment filename
    /// <c>{serviceSegment}-{playlistId}-{slug}-{streamType}.{ext}</c> (the segment comes from the
    /// configured <c>ServiceName</c>, sanitized and falling back to <c>fluxy</c>; sent as an
    /// ASCII <c>filename="..."</c> plus an RFC 5987 <c>filename*=UTF-8''...</c> pair) and
    /// <c>Cache-Control: no-store</c>.
    /// Endpoint-level refusals after the guard (unknown/unsupported playlist type, unknown stream
    /// type, unavailable capability or forbidden stream type) record one best-effort
    /// <c>api_request_failures</c> row through the shared recorder using the guard decision's
    /// resolved client address and answer the same neutral <c>404</c> envelope. The route has no
    /// <c>:guid</c> constraints and matches playlist-type and stream-type slugs
    /// case-insensitively.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("playlist")]
    [PublicApiEndpoint(
        PublicApiAccessKind.PlaylistId,
        NotFoundCode,
        NotFoundMessage)]
    public sealed class PlaylistController : ControllerBase
    {
        /// <summary>The refusal code every inadmissible playlist request answers with.</summary>
        public const string NotFoundCode = "playlist_not_found";

        /// <summary>The refusal sentence every inadmissible playlist request answers with.</summary>
        public const string NotFoundMessage = "There is no playlist for this request.";

        /// <summary>The description recorded for an endpoint-level refusal.</summary>
        public const string MissDescription = "The requested playlist is not available.";

        private readonly IPlaylistService _playlists;
        private readonly IApiRequestFailureRecorder _recorder;
        private readonly IOptions<PublicApiOptions> _options;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlaylistController"/> class.
        /// </summary>
        /// <param name="playlists">Service that validates and renders the playlist.</param>
        /// <param name="recorder">Best-effort failure journal recorder.</param>
        /// <param name="options">Trusted-proxy configuration used to resolve the link authority.</param>
        public PlaylistController(
            IPlaylistService playlists,
            IApiRequestFailureRecorder recorder,
            IOptions<PublicApiOptions> options)
        {
            _playlists = playlists;
            _recorder = recorder;
            _options = options;
        }

        /// <summary>Serves one public playlist, or the neutral 404 envelope.</summary>
        /// <param name="playlistId">Playlist identifier from the route.</param>
        /// <param name="playlistType">Raw playlist-type slug, or null for the default format.</param>
        /// <param name="streamType">Raw stream-type slug, or null for the default stream type.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        [HttpGet("{playlistId}/{playlistType?}/{streamType?}")]
        public async Task<IActionResult> GetPlaylist(
            [FromRoute] string playlistId,
            [FromRoute] string? playlistType,
            [FromRoute] string? streamType,
            CancellationToken cancellationToken)
        {
            var baseUrl = PublicApiRequestAuthority.Resolve(
                HttpContext.Connection.RemoteIpAddress?.ToString(),
                Request.Host.Value,
                Request.Scheme,
                Request.Headers["X-Forwarded-Host"].FirstOrDefault(),
                Request.Headers["X-Forwarded-Proto"].FirstOrDefault(),
                _options.Value.TrustedProxies);

            var outcome = await _playlists.GetPlaylistAsync(
                new PlaylistRequest
                {
                    PlaylistId = playlistId,
                    PlaylistType = playlistType,
                    StreamType = streamType,
                    BaseUrl = baseUrl
                },
                cancellationToken);

            if (!outcome.Found)
            {
                await RecordFailureAsync(playlistId, outcome.FailureReason, cancellationToken);

                Response.Headers.CacheControl = "no-store";

                return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }

            Response.Headers.CacheControl = "no-store";
            Response.Headers.ContentDisposition = PlaylistFileName.ContentDisposition(
                outcome.FileName ?? string.Empty,
                outcome.AsciiFileName ?? string.Empty);

            return Content(
                outcome.Body ?? string.Empty,
                outcome.ContentType ?? "text/plain; charset=utf-8");
        }

        private async Task RecordFailureAsync(
            string playlistId,
            ApiRequestFailureReason? reason,
            CancellationToken cancellationToken)
        {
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
                    Reason = reason ?? ApiRequestFailureReason.UnknownId,
                    Description = MissDescription
                },
                cancellationToken);
        }
    }
}
