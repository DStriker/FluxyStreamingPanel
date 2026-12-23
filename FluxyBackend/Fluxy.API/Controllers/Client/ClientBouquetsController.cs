using Fluxy.API.Contracts.ClientContent;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Content.Interfaces;
using Fluxy.Core.Content.ReadModels;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The client's read-only view of the bouquets catalogue, with active-only content counts.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only active content counts.</b> A stopped stream, an inactive video or a disabled
    /// series is not offered to a client and is not part of the package's size.
    /// </para>
    /// <para>
    /// <b>No content child and no writes.</b> The collection GET is the only route declared;
    /// reordering, per-bouquet and bouquet-content paths all answer
    /// <c>405 method_not_allowed</c> from fences that read no body, no identifier and perform
    /// no database work.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/bouquets")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientBouquetsController : ApiControllerBase
    {
        private readonly IClientBouquetService _bouquets;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientBouquetsController"/> class.
        /// </summary>
        /// <param name="bouquets">Service that reads the active bouquet counts.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientBouquetsController(
            IClientBouquetService bouquets,
            IAntiforgery antiforgery,
            ILogger<ClientBouquetsController> logger)
            : base(antiforgery, logger)
        {
            _bouquets = bouquets;
        }

        /// <summary>Reports every bouquet in the order the installation arranged them.</summary>
        [HttpGet]
        [ProducesResponseType<ClientBouquetListResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetBouquets(CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var items = await _bouquets.GetAllAsync(cancellationToken);

            return Ok(new ClientBouquetListResponse
            {
                Items = items.Select(ToItem).ToList()
            });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the reorder path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "order")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectOrderMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on a per-bouquet path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectBouquetMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the bouquet-content path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/content")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectContentMethod() => ApiResults.MethodNotAllowed();

        private static ClientBouquetItemResponse ToItem(ClientBouquetItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            VideoStreamCount = item.VideoStreamCount,
            AudioStreamCount = item.AudioStreamCount,
            VideoOnDemandCount = item.VideoOnDemandCount,
            SeriesCount = item.SeriesCount
        };
    }
}
