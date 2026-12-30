using Fluxy.API.Controllers.Support;
using Fluxy.API.Middleware;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.PublicAccess.Enums;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Epg
{
    /// <summary>
    /// The anonymous public programme guide endpoint: one playlist identifier in, the
    /// installation-wide XMLTV document or the neutral 404 envelope out.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Anonymous and GET-only.</b> A playlist id is the access credential a player already
    /// holds, so the route carries no <c>[Authorize]</c> and the service validates the id and the
    /// subscription's computed state before serving anything. The endpoint declares only a GET:
    /// every other verb on the route is answered by the shared status-page envelope as
    /// <c>405 method_not_allowed</c> without a CSRF check or a body read, and an unknown extra
    /// segment is the framework's <c>404 not_found</c> envelope.
    /// </para>
    /// <para>
    /// <b>The answer is XML, the refusal is JSON.</b> There is no class-level
    /// <c>[Produces]</c>: a served guide is <c>application/xml; charset=utf-8</c> without a
    /// manual no-store header or ETag, while every refusal - malformed, unknown, expired or
    /// blocked alike - is the same <c>404</c> body with code <c>epg_not_found</c>. Distinguishing
    /// them would make the endpoint an oracle for which playlists exist and which lapsed.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("epg")]
    [PublicApiEndpoint(
        PublicApiAccessKind.PlaylistId,
        NotFoundCode,
        NotFoundMessage)]
    public sealed class EpgController : ControllerBase
    {
        /// <summary>The refusal code every inadmissible playlist answers with.</summary>
        public const string NotFoundCode = "epg_not_found";

        /// <summary>The refusal sentence every inadmissible playlist answers with.</summary>
        public const string NotFoundMessage = "There is no programme guide for this playlist.";

        /// <summary>The media type of a served XMLTV document.</summary>
        public const string GuideMediaType = "application/xml; charset=utf-8";

        private readonly IEpgGuideService _guides;

        /// <summary>
        /// Initializes a new instance of the <see cref="EpgController"/> class.
        /// </summary>
        /// <param name="guides">Service that validates the playlist and serves the guide.</param>
        public EpgController(IEpgGuideService guides)
        {
            _guides = guides;
        }

        /// <summary>Serves the XMLTV guide for one playlist, or the neutral 404.</summary>
        /// <param name="playlistId">Playlist identifier from the route.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        [HttpGet("{playlistId}")]
        public async Task<IActionResult> GetGuide(
            [FromRoute] string playlistId,
            CancellationToken cancellationToken)
        {
            var outcome = await _guides.GetGuideAsync(playlistId, cancellationToken);

            if (outcome.Action is EpgGuideAction.NotFound)
            {
                return ApiResults.NotFound(NotFoundCode, NotFoundMessage);
            }

            return Content(outcome.Xml ?? string.Empty, GuideMediaType);
        }
    }
}
