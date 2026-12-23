using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerContent;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The reseller's read-only view of the audio streams catalogue.
    /// </summary>
    /// <remarks>
    /// The same role-only gate, source-free allowlist and GET-only fence as the video streams
    /// controller. Audio streams carry no programme guide, so no EPG flag is answered.
    /// </remarks>
    [ApiController]
    [Route("reseller/audio-streams")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerAudioStreamsController : ApiControllerBase
    {
        /// <summary>Sentence a kind of stream that names no known member gets.</summary>
        private const string TypeHint =
            "The stream type must be one of: ondemand, redirect.";

        /// <summary>Sentence a state that names no known member gets.</summary>
        private const string StatusHint = "The status must be either running or stopped.";

        /// <summary>Sentence a column that names nothing gets.</summary>
        private const string SortByHint =
            "The sort field must be one of: name, category, status, type.";

        /// <summary>Sentence a direction that names nothing gets.</summary>
        private const string SortOrderHint = "The sort order must be either asc or desc.";

        /// <summary>Sentence an identifier that is not a uuid gets.</summary>
        private const string IdHint = "That value must be the uuid of the row it names.";

        private readonly IAudioStreamService _streams;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerAudioStreamsController"/> class.
        /// </summary>
        /// <param name="streams">Service that reads the streams.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerAudioStreamsController(
            IAudioStreamService streams,
            IAntiforgery antiforgery,
            ILogger<ResellerAudioStreamsController> logger)
            : base(antiforgery, logger)
        {
            _streams = streams;
        }

        /// <summary>Reports one page of the reseller audio streams table.</summary>
        [HttpGet]
        [ProducesResponseType<ResellerAudioStreamPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GetStreams(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = AudioStreamListLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? categoryId = null,
            [FromQuery] string? status = null,
            [FromQuery] string? type = null,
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
            var order = ParseSortOrder(sortOrder);
            var wantedStatus = AudioStreamTextParser.ParseStatusOrNull(status);
            var wantedType = AudioStreamTextParser.ParseTypeOrNull(type);

            Guid? wantedCategory = null;
            var categoryOk = true;

            if (!string.IsNullOrWhiteSpace(categoryId))
            {
                categoryOk = Guid.TryParse(categoryId, out var parsedCategory);
                wantedCategory = categoryOk ? parsedCategory : null;
            }

            var statusOk = wantedStatus is not null || string.IsNullOrWhiteSpace(status);
            var typeOk = wantedType is not null || string.IsNullOrWhiteSpace(type);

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

            if (!categoryOk)
            {
                errors["categoryId"] = [IdHint];
            }

            if (!statusOk)
            {
                errors["status"] = [StatusHint];
            }

            if (!typeOk)
            {
                errors["type"] = [TypeHint];
            }

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var list = await _streams.GetPageAsync(
                page,
                pageSize,
                search,
                wantedCategory,
                wantedStatus,
                wantedType,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ResellerAudioStreamPageResponse
            {
                Items = list.Items.Select(ToItem).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the bulk path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "bulk")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectBulkMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the import path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "import")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectImportMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every per-row method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the start sub-resource.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/start")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectStartMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the stop sub-resource.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/stop")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectStopMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the restart sub-resource.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/restart")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRestartMethod() => MethodNotAllowed();

        private static IActionResult MethodNotAllowed()
            => new ObjectResult(new MessageResponse
            {
                Code = "method_not_allowed",
                Message = "The method is not allowed for this resource."
            })
            { StatusCode = StatusCodes.Status405MethodNotAllowed };

        private static AudioStreamSortOrder? ParseSortOrder(string? value)
            => SortOrderParser.Parse(
                value,
                AudioStreamSortOrder.Ascending,
                AudioStreamSortOrder.Descending);

        private static AudioStreamSortField? ParseSortField(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "name" => AudioStreamSortField.Name,
                "category" => AudioStreamSortField.Category,
                "status" => AudioStreamSortField.Status,
                "type" => AudioStreamSortField.Type,
                _ => null
            };

        private static ResellerAudioStreamItemResponse ToItem(AudioStreamListItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            Status = item.Status.ToString(),
            Type = item.Type.ToString(),
            CategoryId = item.CategoryId.ToString(),
            CategoryName = item.CategoryName,
            LogoUrl = item.LogoUrl
        };
    }
}
