using Fluxy.API.Contracts.ClientContent;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Interfaces;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Series.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The client's read-only view of the active series catalogue.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only active series are answered.</b> The list forces the active predicate before the
    /// count, and the detail reads only an active row: an inactive series answers the same
    /// <c>404 series_not_found</c> as a missing one.
    /// </para>
    /// <para>
    /// <b>The allowlist is four fields.</b> Id, name, poster address and category name only;
    /// state, counts, metadata body, IMDb id, backdrop, plot, cast, director, genres, release
    /// date, rating, transcoding profile, bouquet ids and every source-adjacent field are absent.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> The list and the detail GET are the only
    /// routes declared; every write, bulk, transcode, season and non-GET per-row path answers
    /// <c>405 method_not_allowed</c> from fences that read no body, no identifier and perform
    /// no database work.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/series")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientSeriesController : ApiControllerBase
    {
        private const string SortByHint = "The sort field must be one of: name, category.";

        private const string SortOrderHint = "The sort order must be either asc or desc.";

        private readonly ISeriesService _series;
        private readonly IClientSeriesService _clientSeries;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientSeriesController"/> class.
        /// </summary>
        /// <param name="series">Service that reads the series list.</param>
        /// <param name="clientSeries">Service that reads one active series.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientSeriesController(
            ISeriesService series,
            IClientSeriesService clientSeries,
            IAntiforgery antiforgery,
            ILogger<ClientSeriesController> logger)
            : base(antiforgery, logger)
        {
            _series = series;
            _clientSeries = clientSeries;
        }

        /// <summary>Reports one page of the active series catalogue.</summary>
        [HttpGet]
        [ProducesResponseType<ClientSeriesPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetSeries(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = SeriesListLimits.DefaultPageSize,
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
                SeriesSortOrder.Ascending,
                SeriesSortOrder.Descending);

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    SeriesListLimits.MaxPageSize,
                    SeriesListLimits.MaxSearchLength));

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

            var list = await _series.GetPageAsync(
                page,
                pageSize,
                search,
                categoryId: null,
                status: SeriesStatus.Active,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ClientSeriesPageResponse
            {
                Items = list.Items.Select(ToItem).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Reports one active series with the safe four-field allowlist.</summary>
        [HttpGet("{id:guid}")]
        [ProducesResponseType<ClientSeriesItemResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetSeriesDetail(
            [FromRoute] Guid id,
            CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var series = await _clientSeries.GetActiveAsync(id, cancellationToken);

            return series is null
                ? ApiResults.NotFound("series_not_found", "There is no series with that identifier.")
                : Ok(ToItem(series));
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every non-GET method on a per-series path.</summary>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the bulk path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "bulk")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectBulkMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the transcode-formats path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "transcode-formats")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectTranscodeFormatsMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the seasons path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/seasons")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectSeasonsMethod() => ApiResults.MethodNotAllowed();

        private static SeriesSortField? ParseSortField(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "name" => SeriesSortField.Name,
                "category" => SeriesSortField.Category,
                _ => null
            };

        private static ClientSeriesItemResponse ToItem(SeriesListItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            PosterUrl = item.PosterUrl,
            CategoryName = item.CategoryName
        };

        private static ClientSeriesItemResponse ToItem(ClientSeriesItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            PosterUrl = item.PosterUrl,
            CategoryName = item.CategoryName
        };
    }
}
