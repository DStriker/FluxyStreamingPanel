using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerSubscriptions;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The tariff plans a reseller may sell: read-only, restricted to the plans available to the
    /// caller's own group (or, with an owner, that owner's).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the role, with no permission requirement</b>, the same as every other
    /// <c>reseller/*</c> controller: the base <c>Reseller</c> group holds no permission, so a
    /// stacked one would deny the screen to its only legitimate caller.
    /// </para>
    /// <para>
    /// <b>Read-only is an absence of routing.</b> This controller declares <c>GET</c> (and
    /// <c>GET {id}</c>) and nothing else, so <c>POST</c>, <c>PATCH</c>, <c>PUT</c> and
    /// <c>DELETE</c> answer <c>405 method_not_allowed</c> through the shared status-page envelope -
    /// the <c>admin/stream-problems</c> and <c>admin/mag-events</c> fence, restated. There is no
    /// plan write, no delete and no create on the reseller surface because there is no route to
    /// have one; a disabled button would be a button the server would honour if typed.
    /// </para>
    /// <para>
    /// <b>The owner filter is the one addition beyond the admin read.</b> Without <c>ownerId</c> the
    /// answer is the caller's own group's plans; with it, the resolved owner's - because the form's
    /// picker cannot be owner-scoped from a caller-scoped list alone, and the owner's group and the
    /// caller's need not be the same. An id the caller cannot resolve answers <c>404 owner_not_found</c>.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/tariff-plans")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerTariffPlansController : ApiControllerBase
    {
        private readonly ITariffPlanService _plans;
        private readonly IResellerSubscriptionService _subscriptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerTariffPlansController"/> class.
        /// </summary>
        /// <param name="plans">Service that reads the plans.</param>
        /// <param name="subscriptions">
        /// Service whose owner resolution narrows the read to an owner's group when one is named.
        /// </param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ResellerTariffPlansController(
            ITariffPlanService plans,
            IResellerSubscriptionService subscriptions,
            IAntiforgery antiforgery,
            ILogger<ResellerTariffPlansController> logger)
            : base(antiforgery, logger)
        {
            _plans = plans;
            _subscriptions = subscriptions;
        }

        /// <summary>
        /// Reports one page of the sellable plans, filtered by the resolved owner's group and
        /// ordered the way the query asked.
        /// </summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many plans one page holds.</param>
        /// <param name="search">Case-insensitive substring of the name, or null.</param>
        /// <param name="ownerId">Owner whose group's plans are wanted, as a uuid, or null.</param>
        /// <param name="sortBy">Column to order by; <c>name</c> when absent.</param>
        /// <param name="sortOrder">Direction; <c>asc</c> when absent.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with one page, 400 naming the bounds that were broken, 404 <c>owner_not_found</c>
        /// when an <c>ownerId</c> names an account this reseller cannot resolve.
        /// </returns>
        [HttpGet]
        [ProducesResponseType<ResellerTariffPlanPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetPlans(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = TariffPlanLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? ownerId = null,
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
            var owner = ResellerSubscriptionTextParser.ParseIdentifier(ownerId, "ownerId", errors);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    TariffPlanLimits.MaxPageSize,
                    TariffPlanLimits.MaxSearchLength));

            if (field is null)
            {
                errors["sortBy"] = ["The sort field must be one of: name, cost, createdAt."];
            }

            if (order is null)
            {
                errors["sortOrder"] = ["The sort order must be either asc or desc."];
            }

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var scope = await _subscriptions.ResolveOwnerScopeAsync(subject, owner, cancellationToken);

            if (!scope.Found)
            {
                return OwnerNotFound();
            }

            var list = await _plans.GetPageAsync(
                page,
                pageSize,
                search,
                field!.Value,
                order!.Value,
                cancellationToken,
                scope.GroupId);

            return Ok(new ResellerTariffPlanPageResponse
            {
                Items = list.Items.Select(ToResponse).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Reports one plan in full, for the form's read-only summary.</summary>
        /// <param name="id">Identifier of the plan, in the path.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with the plan, or 404 when there is no such plan.</returns>
        [HttpGet("{id:guid}")]
        [ProducesResponseType<ResellerTariffPlanDetailResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetPlan(
            [FromRoute] Guid id,
            CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            var plan = await _plans.GetAsync(id, cancellationToken);

            return plan is null
                ? Answer(new Core.Subscriptions.Outcomes.TariffPlanOutcome
                {
                    Action = TariffPlanAction.NotFound,
                    PlanId = id
                })
                : Ok(ToDetailResponse(plan));
        }

        /// <summary>Answers <c>405</c> to every method this resource does not own.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod(CancellationToken cancellationToken)
        {
            _ = cancellationToken;
            return MethodNotAllowed();
        }

        /// <summary>Answers <c>405</c> to every per-row method this resource does not own.</summary>
        /// <param name="id">Identifier in the path; deliberately never read.</param>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod([FromRoute] Guid id)
        {
            _ = id;
            return MethodNotAllowed();
        }

        private static IActionResult MethodNotAllowed()
            => new ObjectResult(new MessageResponse
            {
                Code = "method_not_allowed",
                Message = "The method is not allowed for this resource."
            })
            { StatusCode = StatusCodes.Status405MethodNotAllowed };

        private static IActionResult Answer(Core.Subscriptions.Outcomes.TariffPlanOutcome outcome)
        {
            var (status, body) = Contracts.Subscriptions.TariffPlanResponses.Describe(outcome);

            return new ObjectResult(body) { StatusCode = status };
        }

        private static IActionResult OwnerNotFound()
            => new ObjectResult(new MessageResponse
            {
                Code = ResellerSubscriptionResponses.OwnerNotFoundCode,
                Message = "There is no client with that identifier."
            })
            { StatusCode = StatusCodes.Status404NotFound };

        private static ResellerTariffPlanResponse ToResponse(TariffPlanListItem plan) => new()
        {
            Id = plan.Id.ToString(),
            Name = plan.Name,
            IsTrial = plan.IsTrial,
            Cost = plan.Cost,
            DurationValue = plan.DurationValue,
            DurationUnit = TariffPlanTextParser.NameOf(plan.DurationUnit),
            SupportsM3u = plan.SupportsM3u,
            SupportsMag = plan.SupportsMag,
            SupportsEnigma2 = plan.SupportsEnigma2,
            OutputMpegTs = plan.OutputMpegTs,
            OutputHls = plan.OutputHls,
            StrictStbDeviceId = plan.StrictStbDeviceId,
            AllowRestream = plan.AllowRestream,
            MaxConnections = plan.MaxConnections,
            AllowMultipleCountries = plan.AllowMultipleCountries,
            UserGroupCount = plan.UserGroupCount,
            BouquetCount = plan.BouquetCount,
            BouquetNames = plan.BouquetNames
        };

        private static ResellerTariffPlanDetailResponse ToDetailResponse(TariffPlanDetail plan) => new()
        {
            Id = plan.Id.ToString(),
            Name = plan.Name,
            IsTrial = plan.IsTrial,
            Cost = plan.Cost,
            DurationValue = plan.DurationValue,
            DurationUnit = TariffPlanTextParser.NameOf(plan.DurationUnit),
            SupportsM3u = plan.SupportsM3u,
            SupportsMag = plan.SupportsMag,
            SupportsEnigma2 = plan.SupportsEnigma2,
            OutputMpegTs = plan.OutputMpegTs,
            OutputHls = plan.OutputHls,
            StrictStbDeviceId = plan.StrictStbDeviceId,
            AllowRestream = plan.AllowRestream,
            MaxConnections = plan.MaxConnections,
            AllowMultipleCountries = plan.AllowMultipleCountries,
            UserGroupIds = plan.UserGroupIds.Select(id => id.ToString()).ToList(),
            BouquetIds = plan.BouquetIds.Select(id => id.ToString()).ToList(),
            BouquetNames = plan.BouquetNames
        };
    }
}
