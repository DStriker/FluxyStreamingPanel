using Fluxy.API.Contracts.ClientSubscriptions;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Client
{
    /// <summary>
    /// The tariff plans available to the caller's current account group: read-only and
    /// name-sorted only.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The group is resolved from the database, never from the query.</b> The service reads
    /// the caller's account row and passes its current group to the plan page's
    /// <c>availableToGroupId</c> predicate, so a plan offered to another group is invisible.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> Only the collection read is declared; every
    /// other method on the collection and every method - GET included - on a per-plan path
    /// answers <c>405 method_not_allowed</c> from a fence that reads nothing.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/tariff-plans")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientTariffPlansController : ApiControllerBase
    {
        private const string SortByHint = "The sort field must be one of: name.";

        private const string SortOrderHint = "The sort order must be either asc or desc.";

        private readonly IClientTariffPlanService _plans;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientTariffPlansController"/> class.
        /// </summary>
        /// <param name="plans">Service that reads the caller's sellable plans.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientTariffPlansController(
            IClientTariffPlanService plans,
            IAntiforgery antiforgery,
            ILogger<ClientTariffPlansController> logger)
            : base(antiforgery, logger)
        {
            _plans = plans;
        }

        /// <summary>Reports one page of the plans available to the caller's group.</summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many plans one page holds.</param>
        /// <param name="search">Case-insensitive substring of the name, or null.</param>
        /// <param name="sortBy">Column to order by; <c>name</c> is the only accepted value.</param>
        /// <param name="sortOrder">Direction; <c>asc</c> when absent.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with one page, or 400 naming the broken parameters - including <c>sortBy</c> for
        /// <c>cost</c> and <c>createdAt</c>, which this surface deliberately does not offer.
        /// </returns>
        [HttpGet]
        [ProducesResponseType<ClientTariffPlanPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetPlans(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = TariffPlanLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? sortBy = "name",
            [FromQuery] string? sortOrder = "asc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            var field = TariffPlanTextParser.ParseSortField(sortBy);
            var order = TariffPlanTextParser.ParseSortOrder(sortOrder);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    TariffPlanLimits.MaxPageSize,
                    TariffPlanLimits.MaxSearchLength));

            if (field is not TariffPlanSortField.Name)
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

            var list = await _plans.GetPageAsync(
                subject,
                page,
                pageSize,
                search,
                TariffPlanSortField.Name,
                order!.Value,
                cancellationToken);

            return Ok(new ClientTariffPlanPageResponse
            {
                Items = list.Items.Select(ToItemResponse).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on a per-plan path, GET included.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectPlanMethod() => ApiResults.MethodNotAllowed();

        private static ClientTariffPlanItemResponse ToItemResponse(TariffPlanListItem plan) => new()
        {
            Id = plan.Id.ToString(),
            Name = plan.Name,
            IsTrial = plan.IsTrial,
            DurationValue = plan.DurationValue,
            DurationUnit = TariffPlanTextParser.NameOf(plan.DurationUnit),
            SupportsM3u = plan.SupportsM3u,
            SupportsMag = plan.SupportsMag,
            SupportsEnigma2 = plan.SupportsEnigma2,
            OutputMpegTs = plan.OutputMpegTs,
            OutputHls = plan.OutputHls,
            MaxConnections = plan.MaxConnections,
            BouquetNames = plan.BouquetNames.ToList()
        };
    }
}
