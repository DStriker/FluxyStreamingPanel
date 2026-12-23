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
    /// The client's read-only view of the active audio streams catalogue.
    /// </summary>
    /// <remarks>
    /// The same forced running predicate, safe allowlist and GET-only fence as the video
    /// streams controller. Audio streams carry no programme guide, so no guide field exists on
    /// this surface.
    /// </remarks>
    [ApiController]
    [Route("client/audio-streams")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientAudioStreamsController : ApiControllerBase
    {
        private const string SortByHint = "The sort field must be one of: name, category.";

        private const string SortOrderHint = "The sort order must be either asc or desc.";

        private readonly IAudioStreamService _streams;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientAudioStreamsController"/> class.
        /// </summary>
        /// <param name="streams">Service that reads the streams.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientAudioStreamsController(
            IAudioStreamService streams,
            IAntiforgery antiforgery,
            ILogger<ClientAudioStreamsController> logger)
            : base(antiforgery, logger)
        {
            _streams = streams;
        }

        /// <summary>Reports one page of the active audio streams catalogue.</summary>
        [HttpGet]
        [ProducesResponseType<ClientAudioStreamPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetStreams(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = AudioStreamListLimits.DefaultPageSize,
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
                AudioStreamSortOrder.Ascending,
                AudioStreamSortOrder.Descending);

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    AudioStreamListLimits.MaxPageSize,
                    AudioStreamListLimits.MaxSearchLength));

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
                status: AudioStreamStatus.Running,
                type: null,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ClientAudioStreamPageResponse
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

        private static AudioStreamSortField? ParseSortField(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "name" => AudioStreamSortField.Name,
                "category" => AudioStreamSortField.Category,
                _ => null
            };

        private static ClientAudioStreamItemResponse ToItem(AudioStreamListItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            LogoUrl = item.LogoUrl,
            CategoryName = item.CategoryName
        };
    }
}
