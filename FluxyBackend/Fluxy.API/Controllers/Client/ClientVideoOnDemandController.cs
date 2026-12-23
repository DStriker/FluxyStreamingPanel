using Fluxy.API.Contracts.ClientContent;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Interfaces;
using Fluxy.Core.Vod.ReadModels;
using Fluxy.Core.Vod.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The client's read-only view of the active on-demand catalogue.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only active items are answered.</b> The active predicate is forced in the query before
    /// the count, so an inactive item is absent from the list, the search and the total alike.
    /// </para>
    /// <para>
    /// <b>No source or metadata body leaves this surface.</b> The response answers only id,
    /// name, poster address and category name.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> Only the collection GET is declared; every
    /// write, bulk, import, transcode, playback and per-row path answers
    /// <c>405 method_not_allowed</c> from fences that read no body, no identifier and perform
    /// no database work.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/video-on-demand")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientVideoOnDemandController : ApiControllerBase
    {
        private const string SortByHint = "The sort field must be one of: name, category.";

        private const string SortOrderHint = "The sort order must be either asc or desc.";

        private readonly IVodService _items;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientVideoOnDemandController"/> class.
        /// </summary>
        /// <param name="items">Service that reads the on-demand catalogue.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientVideoOnDemandController(
            IVodService items,
            IAntiforgery antiforgery,
            ILogger<ClientVideoOnDemandController> logger)
            : base(antiforgery, logger)
        {
            _items = items;
        }

        /// <summary>Reports one page of the active on-demand catalogue.</summary>
        [HttpGet]
        [ProducesResponseType<ClientVodPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetVideos(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = VodListLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? sortBy = "name",
            [FromQuery] string? sortOrder = "asc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var field = ParseSortField(sortBy);
            var order = SortOrderParser.Parse(
                sortOrder,
                VodSortOrder.Ascending,
                VodSortOrder.Descending);

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    VodListLimits.MaxPageSize,
                    VodListLimits.MaxSearchLength));

            if (field is null)
            {
                errors["sortBy"] = [SortByHint];
            }

            if (order is null)
            {
                errors["sortOrder"] = [SortOrderHint];
            }

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var list = await _items.GetPageAsync(
                page,
                pageSize,
                search,
                categoryId: null,
                status: VodStatus.Active,
                type: null,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ClientVodPageResponse
            {
                Items = list.Items.Select(ToItem).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the bulk path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "bulk")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectBulkMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the import path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "import")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectImportMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the transcode-formats path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "transcode-formats")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectTranscodeFormatsMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on a per-item path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the play path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/play")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectPlayMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the transcode path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/transcodes")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectTranscodeMethod() => ApiResults.MethodNotAllowed();

        private static VodSortField? ParseSortField(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "name" => VodSortField.Name,
                "category" => VodSortField.Category,
                _ => null
            };

        private static ClientVodItemResponse ToItem(VodListItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            PosterUrl = item.PosterUrl,
            CategoryName = item.CategoryName
        };
    }
}
