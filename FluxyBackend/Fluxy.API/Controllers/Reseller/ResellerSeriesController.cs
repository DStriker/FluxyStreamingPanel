using System.Globalization;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerContent;
using Fluxy.API.Contracts.Series;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Interfaces;
using Fluxy.Core.Series.Outcomes;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Series.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The reseller's read-only view of the series catalogue.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the role, with no permission requirement</b>, the same as every other
    /// <c>reseller/*</c> controller: the base <c>Reseller</c> group holds no permission.
    /// </para>
    /// <para>
    /// <b>Both the list and the detail answer the same safe allowlist</b>: no IMDb id, backdrop,
    /// plot, cast, director, genres, transcoding profile, bouquet list or source-adjacent field.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> The controller declares <c>GET</c> on the
    /// collection and on <c>{id}</c>, and every write, bulk, season, transcode and episodes
    /// path answers <c>405 method_not_allowed</c> through explicit fences that read no body, no
    /// identifier and perform no database work.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/series")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerSeriesController : ApiControllerBase
    {
        /// <summary>Sentence a state that names no member gets.</summary>
        private const string StatusHint = "The status must be either active or inactive.";

        /// <summary>Sentence a sort field that names nothing gets.</summary>
        private const string SortByHint =
            "The sort field must be one of: name, category, status, releasedate, rating, " +
            "seasons, episodes.";

        /// <summary>Sentence a direction that names nothing gets.</summary>
        private const string SortOrderHint = "The sort order must be either asc or desc.";

        /// <summary>Sentence an identifier that is not a uuid gets.</summary>
        private const string IdHint = "That value must be the uuid of the row it names.";

        private readonly ISeriesService _series;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerSeriesController"/> class.
        /// </summary>
        /// <param name="series">Service that reads the catalogue.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerSeriesController(
            ISeriesService series,
            IAntiforgery antiforgery,
            ILogger<ResellerSeriesController> logger)
            : base(antiforgery, logger)
        {
            _series = series;
        }

        /// <summary>Reports one page of the reseller series table.</summary>
        [HttpGet]
        [ProducesResponseType<ResellerSeriesPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GetSeries(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = SeriesListLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? categoryId = null,
            [FromQuery] string? status = null,
            [FromQuery] string? sortBy = "name",
            [FromQuery] string? sortOrder = "asc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var field = SeriesTextParser.ParseSeriesSortField(sortBy);
            var order = SortOrderParser.Parse(
                sortOrder,
                SeriesSortOrder.Ascending,
                SeriesSortOrder.Descending);
            var wantedStatus = SeriesTextParser.ParseSeriesStatusOrNull(status);

            Guid? wantedCategory = null;
            var categoryOk = true;

            if (!string.IsNullOrWhiteSpace(categoryId))
            {
                categoryOk = Guid.TryParse(categoryId, out var parsedCategory);
                wantedCategory = categoryOk ? parsedCategory : null;
            }

            var statusOk = wantedStatus is not null || string.IsNullOrWhiteSpace(status);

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

            if (!categoryOk)
            {
                errors["categoryId"] = [IdHint];
            }

            if (!statusOk)
            {
                errors["status"] = [StatusHint];
            }

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var list = await _series.GetPageAsync(
                page,
                pageSize,
                search,
                wantedCategory,
                wantedStatus,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ResellerSeriesPageResponse
            {
                Items = list.Items.Select(ToItem).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Reports one series with the safe allowlist only.</summary>
        [HttpGet("{id:guid}")]
        [ProducesResponseType<ResellerSeriesItemResponse>(StatusCodes.Status200OK)]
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

            var series = await _series.GetAsync(id, cancellationToken);

            return series is null
                ? SeriesNotFound(id)
                : Ok(ToItem(series));
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every per-row method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the bulk path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "bulk")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectBulkMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the transcode formats path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "transcode-formats")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectTranscodeFormatsMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the seasons path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/seasons")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectSeasonsMethod() => MethodNotAllowed();

        private static IActionResult MethodNotAllowed()
            => new ObjectResult(new MessageResponse
            {
                Code = "method_not_allowed",
                Message = "The method is not allowed for this resource."
            })
            { StatusCode = StatusCodes.Status405MethodNotAllowed };

        private static IActionResult SeriesNotFound(Guid seriesId)
        {
            var (status, body) = SeriesResponses.Describe(new SeriesOutcome
            {
                Action = SeriesAction.NotFound,
                SeriesId = seriesId
            });

            return new ObjectResult(body) { StatusCode = status };
        }

        private static ResellerSeriesItemResponse ToItem(SeriesListItem item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            Status = item.Status.ToString(),
            CategoryId = item.CategoryId.ToString(),
            CategoryName = item.CategoryName,
            PosterUrl = item.PosterUrl,
            SeasonsCount = item.SeasonsCount,
            EpisodesCount = item.EpisodesCount,
            ReleaseDate = item.ReleaseDate?.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture),
            Rating = item.Rating
        };

        private static ResellerSeriesItemResponse ToItem(SeriesDetail item) => new()
        {
            Id = item.Id.ToString(),
            Name = item.Name,
            Status = item.Status.ToString(),
            CategoryId = item.CategoryId.ToString(),
            CategoryName = item.CategoryName,
            PosterUrl = item.PosterUrl,
            SeasonsCount = item.SeasonsCount,
            EpisodesCount = item.EpisodesCount,
            ReleaseDate = item.ReleaseDate,
            Rating = item.Rating
        };
    }
}
