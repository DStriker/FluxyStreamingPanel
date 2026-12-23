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
    /// The client's read-only view of the active episodes of one active series.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The parent is checked first.</b> A missing or inactive series answers
    /// <c>404 series_not_found</c> before any query parameter is judged, and the page query
    /// additionally holds the parent active and the episode active in its predicate. Search
    /// matches the display name only and the projection carries no source or image address.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> Only the collection GET is declared; every
    /// other method on the collection and every method - GET included - on a per-episode path
    /// answers <c>405 method_not_allowed</c> from fences that read nothing.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/series/{seriesId:guid}/episodes")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientSeriesEpisodesController : ApiControllerBase
    {
        private const string SortByHint = "The sort field must be one of: season, episode, name.";

        private const string SortOrderHint = "The sort order must be either asc or desc.";

        private readonly IClientEpisodeService _episodes;
        private readonly IClientSeriesService _series;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientSeriesEpisodesController"/> class.
        /// </summary>
        /// <param name="episodes">Service that reads the client's active episode page.</param>
        /// <param name="series">Service used to check the parent series is active.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientSeriesEpisodesController(
            IClientEpisodeService episodes,
            IClientSeriesService series,
            IAntiforgery antiforgery,
            ILogger<ClientSeriesEpisodesController> logger)
            : base(antiforgery, logger)
        {
            _episodes = episodes;
            _series = series;
        }

        /// <summary>Reports one page of the active episodes of one active series.</summary>
        [HttpGet]
        [ProducesResponseType<ClientEpisodePageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetEpisodes(
            [FromRoute] Guid seriesId,
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = EpisodeListLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? sortBy = "season",
            [FromQuery] string? sortOrder = "asc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            // The parent check runs before query validation, so a request under a missing or
            // inactive series answers 404 rather than a validation refusal.
            if (await _series.GetActiveAsync(seriesId, cancellationToken) is null)
            {
                return ApiResults.NotFound(
                    "series_not_found",
                    "There is no series with that identifier.");
            }

            var field = ParseSortField(sortBy);
            var order = SortOrderParser.Parse(
                sortOrder,
                EpisodeSortOrder.Ascending,
                EpisodeSortOrder.Descending);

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

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var list = await _episodes.GetPageAsync(
                seriesId,
                page,
                pageSize,
                search,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ClientEpisodePageResponse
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

        /// <summary>Answers <c>405</c> to every method on a per-episode path, GET included.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{episodeId:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectEpisodeMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on an episode's transcode path.</summary>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{episodeId:guid}/transcodes")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectEpisodeTranscodeMethod() => ApiResults.MethodNotAllowed();

        private static EpisodeSortField? ParseSortField(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "season" => EpisodeSortField.Season,
                "episode" => EpisodeSortField.Episode,
                "name" => EpisodeSortField.Name,
                _ => null
            };

        private static ClientEpisodeItemResponse ToItem(ClientEpisodeListItem item) => new()
        {
            Id = item.Id.ToString(),
            SeasonNumber = item.SeasonNumber,
            EpisodeNumber = item.EpisodeNumber,
            Name = item.Name
        };
    }
}
