using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.Servers;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Servers.Interfaces;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The servers a reseller may place a subscription on: a bare picker of <c>{id, name}</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the role, with no permission requirement</b>, the same as every other
    /// <c>reseller/*</c> controller. Reading a server's name to choose it is part of filling the
    /// subscription form, not of browsing the server table, so the picker reuses
    /// <see cref="IServerService.GetOptionsAsync"/> rather than a second read.
    /// </para>
    /// <para>
    /// <b>Read-only by route absence.</b> This controller declares <c>GET options</c> only; every
    /// other method and address answers <c>405 method_not_allowed</c> through the shared status-page
    /// envelope. There is no server write on the reseller surface because there is no route to have
    /// one.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/servers")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerServersController : ApiControllerBase
    {
        private readonly IServerService _servers;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerServersController"/> class.
        /// </summary>
        /// <param name="servers">Service that reads the server picker.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerServersController(
            IServerService servers,
            IAntiforgery antiforgery,
            ILogger<ResellerServersController> logger)
            : base(antiforgery, logger)
        {
            _servers = servers;
        }

        /// <summary>Reports every server as a picker entry, ordered by name.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with a bare array of <c>{id, name}</c> rows.</returns>
        [HttpGet("options")]
        [ProducesResponseType<IReadOnlyList<ServerOptionResponse>>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetOptions(CancellationToken cancellationToken)
        {
            NoStore();

            var options = await _servers.GetOptionsAsync(cancellationToken);

            return Ok(options.Select(option => new ServerOptionResponse
            {
                Id = option.Id.ToString(),
                Name = option.Name,
                TimeshiftOnly = option.TimeshiftOnly
            }).ToList());
        }

        /// <summary>Answers <c>405</c> to every method the collection does not own.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        /// <remarks>
        /// The fence is the absence of a handler: there is no server write on this surface, so a
        /// <c>POST</c> or any other method is answered through the shared envelope and no row is
        /// touched.
        /// </remarks>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            return MethodNotAllowed();
        }

        /// <summary>Answers <c>405</c> to every method the picker address does not own.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", Route = "options")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectOptionsMethod(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            return MethodNotAllowed();
        }

        private static IActionResult MethodNotAllowed()
            => new ObjectResult(new MessageResponse
            {
                Code = "method_not_allowed",
                Message = "The method is not allowed for this resource."
            })
            { StatusCode = StatusCodes.Status405MethodNotAllowed };
    }
}
