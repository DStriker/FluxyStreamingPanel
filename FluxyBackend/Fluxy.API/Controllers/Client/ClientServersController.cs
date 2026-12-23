using Fluxy.API.Contracts.ClientServers;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Servers.Interfaces;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The servers a client may choose as a subscription's preferred server: a bare picker of
    /// <c>{id, name}</c>, read-only and ordered by name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the Client role alone, with no permission requirement</b>, matching every
    /// other <c>client/*</c> controller. Reading a server's name to choose it is part of editing
    /// the caller's own subscription, so the picker reuses the neutral
    /// <see cref="IServerService.GetOptionsAsync"/> rather than exposing the server table.
    /// </para>
    /// <para>
    /// <b>Read-only by route absence.</b> The controller declares only <c>GET options</c>; the
    /// collection, the options address and a per-server address answer every method they do not
    /// own with <c>405 method_not_allowed</c>, and the safe contract carries only id and name.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/servers")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientServersController : ApiControllerBase
    {
        private readonly IServerService _servers;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientServersController"/> class.
        /// </summary>
        /// <param name="servers">Service that reads the ordered server picker.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientServersController(
            IServerService servers,
            IAntiforgery antiforgery,
            ILogger<ClientServersController> logger)
            : base(antiforgery, logger)
        {
            _servers = servers;
        }

        /// <summary>Reports every server as a picker entry, ordered by name.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with a bare array of <c>{id, name}</c> rows, marked no-store.</returns>
        [HttpGet("options")]
        [ProducesResponseType<IReadOnlyList<ClientServerOptionResponse>>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetOptions(CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var options = await _servers.GetOptionsAsync(cancellationToken);

            return Ok(options.Select(option => new ClientServerOptionResponse
            {
                Id = option.Id.ToString(),
                Name = option.Name
            }).ToList());
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method other than GET on the picker address.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", Route = "options")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectOptionsMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on a per-server path, GET included.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectServerMethod() => ApiResults.MethodNotAllowed();
    }
}
