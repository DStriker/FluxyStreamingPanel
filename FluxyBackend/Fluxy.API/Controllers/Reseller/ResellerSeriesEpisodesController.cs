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
    /// The reseller's read-only view of the episodes of one series.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The controller uses the dedicated source-free episode service: the search matches the
    /// display name only and the response carries no source or image address.
    /// </para>
    /// <para>
    /// The series existence check runs before any query validation, as on the admin surface, so
    /// a request under a missing series answers <c>404 series_not_found</c> rather than a
    /// validation refusal.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/series/{seriesId:guid}/episodes")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerSeriesEpisodesController : ApiControllerBase
    {
        /// <summary>Sentence a state that names no member gets.</summary>
        private const string StatusHint = "The status must be either active or inactive.";

        /// <summary>Sentence a delivery kind that names no member gets.</summary>
        private const string TypeHint = "The type must be either relay or redirect.";

        /// <summary>Sentence a sort field that names nothing gets.</summary>
        private const string SortByHint =
            "The sort field must be one of: season, episode, name, status, type, " +
            "releasedate, rating.";

        /// <summary>Sentence a direction that names nothing gets.</summary>
        private const string SortOrderHint = "The sort order must be either asc or desc.";

        /// <summary>Sentence a season number that is not one gets.</summary>
        private const string SeasonHint = "The season number must be between 1 and 999.";

        private readonly IResellerEpisodeService _episodes;
        private readonly ISeriesService _series;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerSeriesEpisodesController"/> class.
        /// </summary>
        /// <param name="episodes">Service that reads the episodes for a reseller.</param>
        /// <param name="series">Service used to refuse a request under a missing series.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerSeriesEpisodesController(
            IResellerEpisodeService episodes,
            ISeriesService series,
            IAntiforgery antiforgery,
            ILogger<ResellerSeriesEpisodesController> logger)
            : base(antiforgery, logger)
        {
            _episodes = episodes;
            _series = series;
        }

        /// <summary>Reports one page of the reseller episode table of one series.</summary>
        [HttpGet]
        [ProducesResponseType<ResellerEpisodePageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetEpisodes(
            [FromRoute] Guid seriesId,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = EpisodeListLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? seasonNumber = null,
            [FromQuery] string? status = null,
            [FromQuery] string? type = null,
            [FromQuery] string? sortBy = "season",
            [FromQuery] string? sortOrder = "asc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            if (!await _series.ExistsAsync(seriesId, cancellationToken))
            {
                return SeriesNotFound(seriesId);
            }

            var field = SeriesTextParser.ParseEpisodeSortField(sortBy);
            var order = SortOrderParser.Parse(
                sortOrder,
                EpisodeSortOrder.Ascending,
                EpisodeSortOrder.Descending);
            var wantedStatus = SeriesTextParser.ParseEpisodeStatusOrNull(status);
            var wantedType = SeriesTextParser.ParseEpisodeTypeOrNull(type);

            int? wantedSeason = null;
            var seasonOk = true;

            if (!string.IsNullOrWhiteSpace(seasonNumber))
            {
                if (int.TryParse(seasonNumber, out var parsedSeason)
                    && parsedSeason is >= SeriesLimits.SeasonNumberMin
                        and <= SeriesLimits.SeasonNumberMax)
                {
                    wantedSeason = parsedSeason;
                }
                else
                {
                    seasonOk = false;
                }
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
                    EpisodeListLimits.MaxPageSize,
                    EpisodeListLimits.MaxSearchLength));

            if (field is null)
            {
                errors["sortBy"] = [SortByHint];
            }

            if (order is null)
            {
                errors["sortOrder"] = [SortOrderHint];
            }

            if (!seasonOk)
            {
                errors["seasonNumber"] = [SeasonHint];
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

            var list = await _episodes.GetPageAsync(
                seriesId,
                page,
                pageSize,
                search,
                wantedSeason,
                wantedStatus,
                wantedType,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ResellerEpisodePageResponse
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

        /// <summary>Answers <c>405</c> to every method on one episode.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{episodeId:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectEpisodeMethod() => MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on an episode's transcode path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{episodeId:guid}/transcodes")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectEpisodeTranscodeMethod() => MethodNotAllowed();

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

        private static ResellerEpisodeItemResponse ToItem(ResellerEpisodeListItem item) => new()
        {
            Id = item.Id.ToString(),
            SeriesId = item.SeriesId.ToString(),
            SeasonNumber = item.SeasonNumber,
            EpisodeNumber = item.EpisodeNumber,
            Name = item.Name,
            Status = item.Status.ToString(),
            Type = item.Type.ToString(),
            ReleaseDate = item.ReleaseDate?.ToString(
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture),
            Rating = item.Rating
        };
    }
}
