using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.Content;
using Fluxy.API.Contracts.ResellerContent;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Content.Interfaces;
using Fluxy.Core.Content.Outcomes;
using Fluxy.Core.Content.ReadModels;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The reseller's read-only view of the bouquets and what one bouquet holds.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the role, with no permission requirement</b>, the same as every other
    /// <c>reseller/*</c> controller.
    /// </para>
    /// <para>
    /// <b>The content answer is members-only.</b> The admin surface answers what the bouquet
    /// holds and everything else the catalogue contains; the reseller surface deliberately
    /// answers only the members and never the <c>available</c> list.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> Only two <c>GET</c> routes are declared, and
    /// every write, reorder and per-row method answers <c>405 method_not_allowed</c> through
    /// explicit fences that read no body, no identifier and perform no database work.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/bouquets")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerBouquetsController : ApiControllerBase
    {
        private readonly IBouquetService _bouquets;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerBouquetsController"/> class.
        /// </summary>
        /// <param name="bouquets">Service that reads the bouquets.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerBouquetsController(
            IBouquetService bouquets,
            IAntiforgery antiforgery,
            ILogger<ResellerBouquetsController> logger)
            : base(antiforgery, logger)
        {
            _bouquets = bouquets;
        }

        /// <summary>Reports every bouquet in the order an operator arranged them in.</summary>
        [HttpGet]
        [ProducesResponseType<ResellerBouquetListResponse>(StatusCodes.Status200OK)]
        public async Task<IActionResult> GetBouquets(CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var items = await _bouquets.GetAllAsync(cancellationToken);

            return Ok(new ResellerBouquetListResponse
            {
                Items = items.Select(ToItem).ToList()
            });
        }

        /// <summary>Reports what one bouquet holds of one content kind, members only.</summary>
        [HttpGet("{id:guid}/content")]
        [ProducesResponseType<ResellerBouquetContentResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetContent(
            [FromRoute] Guid id,
            [FromQuery] string? contentType,
            CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var wantedType = ContentTypeTextParser.ParseOrNull(contentType);

            if (wantedType is null)
            {
                return ApiResults.ValidationFailed(new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    ["contentType"] = [ContentTypeTextParser.Hint]
                });
            }

            var content = await _bouquets.GetContentAsync(id, wantedType.Value, cancellationToken);

            return content is null
                ? BouquetNotFound(id)
                : Ok(new ResellerBouquetContentResponse
                {
                    Members = content.Members.Select(ToMember).ToList()
                });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the reorder path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "order")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectOrderMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on one bouquet.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectBouquetMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every write on the content sub-resource.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/content")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectContentMethod() => MethodNotAllowed();

        private static IActionResult MethodNotAllowed()
            => new ObjectResult(new MessageResponse
            {
                Code = "method_not_allowed",
                Message = "The method is not allowed for this resource."
            })
            { StatusCode = StatusCodes.Status405MethodNotAllowed };

        private static IActionResult BouquetNotFound(Guid bouquetId)
        {
            var (status, body) = BouquetResponses.Describe(new BouquetOutcome
            {
                Action = BouquetAction.NotFound,
                BouquetId = bouquetId
            });

            return new ObjectResult(body) { StatusCode = status };
        }

        private static ResellerBouquetItemResponse ToItem(BouquetListItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            SortOrder = item.SortOrder,
            VideoStreamCount = item.VideoStreamCount,
            AudioStreamCount = item.AudioStreamCount,
            VideoOnDemandCount = item.VideoOnDemandCount,
            SeriesCount = item.SeriesCount
        };

        private static ResellerBouquetMemberResponse ToMember(BouquetMember member) => new()
        {
            Id = member.Id.ToString(),
            Name = member.Name,
            CategoryId = member.CategoryId.ToString(),
            CategoryName = member.CategoryName
        };
    }
}
