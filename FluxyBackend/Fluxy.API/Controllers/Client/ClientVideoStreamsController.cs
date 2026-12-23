using Fluxy.API.Contracts.ClientContent;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The client's read-only view of the active video streams catalogue.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only active (running) streams are answered.</b> The running predicate is forced in
    /// the query before the count, so an inactive stream is absent from the list, the search and
    /// the total alike.
    /// </para>
    /// <para>
    /// <b>No source leaves this surface.</b> The response answers only the display allowlist:
    /// id, name, logo and category name. State, kind, programme guide flags, active source,
    /// sources, files, restream parameters and every server or transcoding reference are absent.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> Only the collection GET is declared and every
    /// write, bulk, import, per-row and state-transition path answers
    /// <c>405 method_not_allowed</c> from fences that read no body, no identifier and perform
    /// no database work.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/video-streams")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientVideoStreamsController : ApiControllerBase
    {
        private const string SortByHint = "The sort field must be one of: name, category.";

        private const string SortOrderHint = "The sort order must be either asc or desc.";

        private readonly IVideoStreamService _streams;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientVideoStreamsController"/> class.
        /// </summary>
        /// <param name="streams">Service that reads the streams.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientVideoStreamsController(
            IVideoStreamService streams,
            IAntiforgery antiforgery,
            ILogger<ClientVideoStreamsController> logger)
            : base(antiforgery, logger)
        {
            _streams = streams;
        }

        /// <summary>Reports one page of the active video streams catalogue.</summary>
        [HttpGet]
        [ProducesResponseType<ClientVideoStreamPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetStreams(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = VideoStreamListLimits.DefaultPageSize,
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
                VideoStreamSortOrder.Ascending,
                VideoStreamSortOrder.Descending);

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    VideoStreamListLimits.MaxPageSize,
                    VideoStreamListLimits.MaxSearchLength));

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

            var list = await _streams.GetPageAsync(
                page,
                pageSize,
                search,
                categoryId: null,
                status: VideoStreamStatus.Running,
                type: null,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ClientVideoStreamPageResponse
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

        /// <summary>Answers <c>405</c> to every method on a per-stream path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the start path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/start")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectStartMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the stop path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/stop")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectStopMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the restart path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/restart")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRestartMethod() => ApiResults.MethodNotAllowed();

        private static VideoStreamSortField? ParseSortField(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "name" => VideoStreamSortField.Name,
                "category" => VideoStreamSortField.Category,
                _ => null
            };

        private static ClientVideoStreamItemResponse ToItem(VideoStreamListItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            LogoUrl = item.LogoUrl,
            CategoryName = item.CategoryName
        };
    }
}
