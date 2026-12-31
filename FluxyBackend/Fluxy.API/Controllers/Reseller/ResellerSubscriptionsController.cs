using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerSubscriptions;
using Fluxy.API.Contracts.Subscriptions;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.Outcomes;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The reseller's own subscriptions: the rows it issued, narrowed to itself and priced against
    /// its own balance.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The gate is the role, with no permission requirement.</b> <see cref="AuthenticationExtensions.ResellerPolicy"/>
    /// admits a reseller and nothing else; the base <c>Reseller</c> group holds no permission at
    /// all, so a policy stacking one would deny the screen to its only legitimate caller.
    /// </para>
    /// <para>
    /// <b>The subject comes from the token and nowhere else.</b> Every action reads
    /// <c>User.UserId()</c>; a <c>creatorId</c> or <c>resellerId</c> in the query is not a
    /// parameter and is ignored. The service narrows every row to that subject through one
    /// ownership gate, and a foreign row answers <c>404 subscription_not_found</c> identically to a
    /// row that does not exist - the endpoint is not an oracle for another reseller's rows.
    /// </para>
    /// <para>
    /// <b>Every write checks CSRF first, every read carries <c>no-store</c>.</b> A request without
    /// the antiforgery pair is not this application's request, and that refusal has to be the one
    /// the caller is told about; a body or query is judged only after it.
    /// </para>
    /// <para>
    /// <b>402 Payment Required is a deliberate departure.</b> <c>insufficient_credits</c> answers
    /// <c>402</c> because the request is well-formed and the refusal is about the account's
    /// balance, not a malformed field - the client must be able to branch on "top up and retry"
    /// without parsing a field error. It is recorded with the feature's other departures.
    /// </para>
    /// <para>
    /// <b>There is no delete, no owner transfer and no plan change.</b> The reseller patch command
    /// has no member for any of them, so the absence of a route is the fence rather than a hidden
    /// button; a <c>{id}</c> address answers <c>404 subscription_not_found</c> to a <c>DELETE</c>
    /// or <c>PUT</c> because that operation does not exist on this resource.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/subscriptions")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerSubscriptionsController : ApiControllerBase
    {
        /// <summary>Sentence an owner that cannot be resolved gets.</summary>
        private const string OwnerNotFoundMessage = "There is no client with that username.";

        private readonly IResellerSubscriptionService _subscriptions;
        private readonly ISubscriptionConnectionResetService _connectionReset;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerSubscriptionsController"/> class.
        /// </summary>
        /// <param name="subscriptions">Service that reads and changes the caller's rows.</param>
        /// <param name="connectionReset">Service that resets the active connections of one owned row.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the changes worth remembering are reported to.</param>
        public ResellerSubscriptionsController(
            IResellerSubscriptionService subscriptions,
            ISubscriptionConnectionResetService connectionReset,
            IAntiforgery antiforgery,
            ILogger<ResellerSubscriptionsController> logger)
            : base(antiforgery, logger)
        {
            _subscriptions = subscriptions;
            _connectionReset = connectionReset;
        }

        /// <summary>
        /// Reports one page of the caller's own subscriptions, filtered and ordered the way the
        /// query asked.
        /// </summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many subscriptions one page holds.</param>
        /// <param name="search">Substring of the playlist id or either MAC, or null.</param>
        /// <param name="ownerId">Owner to keep, as a uuid, or null.</param>
        /// <param name="status">Computed state to keep, or null for every state.</param>
        /// <param name="sortBy">Column to order by; <c>createdAt</c> when absent.</param>
        /// <param name="sortOrder">Direction; <c>desc</c> when absent.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with one page, 400 naming the parameters that were broken, 401 through the shared
        /// result handler for a token with no subject, and the role policy's own 403 before any of
        /// that.
        /// </returns>
        /// <remarks>
        /// A <c>creatorId</c> or <c>resellerId</c> in the query is ignored: the issuer is the
        /// subject and the service forces it, so no query value can widen the page past the
        /// caller's own rows. An <c>ownerId</c> can only narrow within that set.
        /// </remarks>
        [HttpGet]
        [ProducesResponseType<ResellerSubscriptionPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> GetSubscriptions(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = SubscriptionLimits.DefaultPageSize,
            [FromQuery] string? search = null,
            [FromQuery] string? ownerId = null,
            [FromQuery] string? status = null,
            [FromQuery] string? sortBy = "createdAt",
            [FromQuery] string? sortOrder = "desc",
            CancellationToken cancellationToken = default)
        {
            NoStore();

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            var field = ResellerSubscriptionTextParser.ParseSortField(sortBy);
            var order = ResellerSubscriptionTextParser.ParseSortOrder(sortOrder);
            var wantedStatus = ParseStatus(status, errors);
            var owner = ResellerSubscriptionTextParser.ParseIdentifier(ownerId, "ownerId", errors);

            ListQueryErrors.Merge(
                errors,
                ListQueryErrors.Common(
                    page,
                    pageSize,
                    search,
                    SubscriptionLimits.MaxPageSize,
                    SubscriptionLimits.MaxSearchLength));

            if (field is null)
            {
                errors["sortBy"] = [ResellerSubscriptionTextParser.SortByHint];
            }

            if (order is null)
            {
                errors["sortOrder"] = [ResellerSubscriptionTextParser.SortOrderHint];
            }

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var list = await _subscriptions.GetPageAsync(
                subject,
                page,
                pageSize,
                search,
                owner,
                wantedStatus,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ResellerSubscriptionPageResponse
            {
                Items = list.Items.Select(ToItemResponse).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Reports one of the caller's own subscriptions in full, for the edit form.</summary>
        /// <param name="id">Identifier of the subscription, in the path.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with the subscription, or 404 <c>subscription_not_found</c> for a row that does not
        /// exist and for one that belongs to another reseller alike.
        /// </returns>
        [HttpGet("{id:guid}")]
        [ProducesResponseType<ResellerSubscriptionDetailResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> GetSubscription(
            [FromRoute] Guid id,
            CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var detail = await _subscriptions.GetAsync(subject, id, cancellationToken);

            return detail is null
                ? Answer(new ResellerSubscriptionOutcome
                {
                    Action = Core.Subscriptions.Enums.ResellerSubscriptionAction.NotFound,
                    SubscriptionId = id
                })
                : Ok(ToDetailResponse(detail));
        }

        /// <summary>Reports the distinct owners of the caller's own subscriptions, for the filter.</summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with one entry per owner, in a deterministic order.</returns>
        [HttpGet("owners")]
        [ProducesResponseType<IReadOnlyList<ResellerSubscriptionOwnerResponse>>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetOwners(CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var owners = await _subscriptions.GetOwnersAsync(subject, cancellationToken);

            return Ok(owners.Select(owner => new ResellerSubscriptionOwnerResponse
            {
                Id = owner.Id.ToString(),
                Username = owner.Username
            }).ToList());
        }

        /// <summary>
        /// Resolves a typed username as a possible owner: the caller itself or a client.
        /// </summary>
        /// <param name="username">Login name the form typed.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with <c>found</c> and, when found, the account; a misss answers <c>found: false</c>
        /// with the same shape for an administrator, another reseller and an unknown name.
        /// </returns>
        /// <remarks>
        /// The authoritative check is repeated on create; this only drives the form's found /
        /// not-found state. A miss is not a 404 and carries no identifier, so the endpoint is not
        /// an existence oracle for accounts the caller may not sell to.
        /// </remarks>
        [HttpGet("owners/lookup")]
        [ProducesResponseType<ResellerOwnerLookupResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> LookupOwner(
            [FromQuery] string? username,
            CancellationToken cancellationToken)
        {
            NoStore();

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var resolution = await _subscriptions.LookupOwnerAsync(
                subject,
                username,
                cancellationToken);

            return Ok(new ResellerOwnerLookupResponse
            {
                Found = resolution.Found,
                UserId = resolution.Id?.ToString(),
                Username = resolution.Username,
                Role = resolution.Role?.ToString()
            });
        }

        /// <summary>
        /// Issues a subscription to itself or a client under a mandatory plan, charging its cost.
        /// </summary>
        /// <param name="request">The subscription to create.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 201 with a <c>Location</c> naming the new subscription on success, 400 with the rejected
        /// fields, 402 <c>insufficient_credits</c> when the balance cannot pay, 409 when another
        /// subscription holds that playlist id or MAC, and 400 <c>csrf_invalid</c> without the
        /// antiforgery pair.
        /// </returns>
        /// <remarks>
        /// The issuer is stamped from the session and never from the body, and every plan-owned
        /// field is derived from the plan: the expiry, the ceiling, the formats, the bouquets, the
        /// locks, the trial and restream flags. The owner is re-resolved here even though the form
        /// looked it up already - the lookup is UI state and this is the authority.
        /// </remarks>
        [HttpPost]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status201Created)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status402PaymentRequired)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> CreateSubscription(
            [FromBody] CreateResellerSubscriptionRequest request,
            CancellationToken cancellationToken)
        {
            if (await RejectsCsrfAsync() is { } csrfFailure)
            {
                return csrfFailure;
            }

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            // A plan is mandatory, and its identifier is judged here so a missing or malformed one
            // is refused under its own field before the service is asked anything.
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            if (string.IsNullOrWhiteSpace(request.TariffPlanId))
            {
                errors[nameof(CreateResellerSubscriptionRequest.TariffPlanId)] =
                    ResellerSubscriptionRules.PlanRequiredRule;
            }

            var plan = ResellerSubscriptionTextParser.ParseIdentifier(
                request.TariffPlanId,
                nameof(CreateResellerSubscriptionRequest.TariffPlanId),
                errors);

            var preferredServerId = ResellerSubscriptionTextParser.ParseIdentifier(
                request.PreferredServerId,
                nameof(CreateResellerSubscriptionRequest.PreferredServerId),
                errors);

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var outcome = await _subscriptions.CreateAsync(
                subject,
                new NewResellerSubscription
                {
                    OwnerUsername = request.OwnerUsername?.Trim() ?? string.Empty,
                    TariffPlanId = plan,
                    PlaylistId = request.PlaylistId,
                    MagMac = request.MagMac,
                    Enigma2Mac = request.Enigma2Mac,
                    IpWhitelist = request.IpWhitelist ?? [],
                    UserAgentWhitelist = request.UserAgentWhitelist ?? [],
                    PreferredServerId = preferredServerId
                },
                cancellationToken);

            var (statusCode, body) = ResellerSubscriptionResponses.Describe(outcome);

            if (statusCode == StatusCodes.Status201Created)
            {
                Response.Headers.Location = $"/reseller/subscriptions/{outcome.SubscriptionId}";
            }

            return StatusCode(statusCode, body);
        }

        /// <summary>Changes the fields a plan does not own. An absent field is left alone.</summary>
        /// <param name="id">Identifier of the subscription to change, in the path.</param>
        /// <param name="request">The fields to change.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 when it was written, 400 with the rejected fields, 404 when the row is not the
        /// caller's, 409 when another subscription holds that playlist id or MAC.
        /// </returns>
        /// <remarks>
        /// <b>Ownership is checked by the service first</b>, before any field is judged, so a
        /// foreign row answers 404 and nothing of it is written. A known plan or owner field the
        /// body <i>sent</i> is refused by its camelCase name rather than silently dropped - that is
        /// why the contract declares them even though the command cannot carry them.
        /// </remarks>
        [HttpPatch("{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> UpdateSubscription(
            [FromRoute] Guid id,
            [FromBody] UpdateResellerSubscriptionRequest request,
            CancellationToken cancellationToken)
        {
            if (await RejectsCsrfAsync() is { } csrfFailure)
            {
                return csrfFailure;
            }

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            var refused = SentForbiddenFields(request);

            if (refused.Count > 0)
            {
                return ApiResults.ValidationFailed(refused);
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            var preferredServerId = ResellerSubscriptionTextParser.ParseIdentifier(
                request.PreferredServerId,
                nameof(UpdateResellerSubscriptionRequest.PreferredServerId),
                errors);

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var outcome = await _subscriptions.UpdateAsync(
                subject,
                id,
                new ResellerSubscriptionPatch
                {
                    PlaylistId = request.PlaylistId,
                    MagMac = request.MagMac,
                    Enigma2Mac = request.Enigma2Mac,
                    IpWhitelist = request.IpWhitelist,
                    UserAgentWhitelist = request.UserAgentWhitelist,
                    PreferredServerId = preferredServerId,
                    ClearPreferredServer = request.ClearPreferredServer ?? false
                },
                cancellationToken);

            return Answer(outcome);
        }

        /// <summary>Extends the caller's subscription from its end, charging the plan's cost again.</summary>
        /// <param name="id">Identifier of the subscription, in the path.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 <c>subscription_prolonged</c>, 400 naming the plan field when the row has no plan,
        /// 402 <c>insufficient_credits</c> when the balance cannot pay, or 404.
        /// </returns>
        /// <remarks>
        /// A recorded departure from the REST shape of this resource, the same one the admin
        /// prolongation records: a renewal is a state transition with rules of its own - it reads
        /// the current expiry, keeps whatever time is left, refuses a plan-less row and charges the
        /// caller - and a <c>PATCH</c> would make the caller compute the new date.
        /// </remarks>
        [HttpPost("{id:guid}/prolong")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status402PaymentRequired)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> ProlongSubscription(
            [FromRoute] Guid id,
            CancellationToken cancellationToken)
        {
            if (await RejectsCsrfAsync() is { } csrfFailure)
            {
                return csrfFailure;
            }

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            return Answer(await _subscriptions.ProlongAsync(subject, id, cancellationToken));
        }

        /// <summary>
        /// Resets every active connection of one of the caller's own subscriptions.
        /// </summary>
        /// <param name="id">Identifier of the subscription, in the path.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 <c>connections_reset</c> with the reset count, 400 <c>csrf_invalid</c>, or the same
        /// 404 <c>subscription_not_found</c> for a foreign and a missing row alike.
        /// </returns>
        /// <remarks>
        /// The role policy is the class gate with no stacked permission; ownership is narrowed in
        /// the reset service by <c>ResellerId == subject</c>. No new permission or migration.
        /// </remarks>
        [HttpPost("{id:guid}/reset-connections")]
        [ProducesResponseType<ResetSubscriptionConnectionsResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public async Task<IActionResult> ResetConnections(
            [FromRoute] Guid id,
            CancellationToken cancellationToken)
        {
            if (await RejectsCsrfAsync() is { } csrfFailure)
            {
                return csrfFailure;
            }

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            NoStore();

            var outcome = await _connectionReset.ResetAsync(
                id,
                resellerId: subject,
                ownerId: null,
                cancellationToken);

            if (!outcome.Found)
            {
                return ApiResults.NotFound(
                    "subscription_not_found",
                    "There is no subscription with that identifier.");
            }

            var message = outcome.ResetCount == 1
                ? "1 active connection was reset."
                : $"{outcome.ResetCount} active connections were reset.";

            return Ok(new ResetSubscriptionConnectionsResponse
            {
                Code = "connections_reset",
                Message = message,
                ResetCount = outcome.ResetCount
            });
        }

        /// <summary>
        /// Mints a playlist id no subscription holds yet, without writing anything.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with a fresh 32-hex identifier.</returns>
        /// <remarks>
        /// <b>A recorded departure from the REST shape of the resource</b>, the one
        /// <c>POST /admin/subscriptions/playlist-id</c> records: it mints a value rather than
        /// writing a resource, because the form has to show the identifier it is about to store and
        /// may regenerate it before saving. There is no noun to <c>GET</c> - the identifier does not
        /// exist until the save stores it - and a <c>GET</c> that minted one would be a cacheable
        /// request with a different answer every time.
        /// </remarks>
        [HttpPost("playlist-id")]
        [ProducesResponseType<SubscriptionPlaylistIdResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        public async Task<IActionResult> GeneratePlaylistId(CancellationToken cancellationToken)
        {
            if (await RejectsCsrfAsync() is { } csrfFailure)
            {
                return csrfFailure;
            }

            return Ok(new SubscriptionPlaylistIdResponse
            {
                PlaylistId = await _subscriptions.GeneratePlaylistIdAsync(cancellationToken)
            });
        }

        /// <summary>
        /// Answers <c>404</c> to the per-row methods this resource does not own.
        /// </summary>
        /// <param name="id">Identifier in the path; deliberately never read.</param>
        /// <returns>404 <c>subscription_not_found</c>.</returns>
        /// <remarks>
        /// <b>The fence is the absence of a capability, and this declares only that absence.</b> A
        /// reseller cannot delete a subscription or replace one wholesale; those operations have no
        /// command member, so a <c>{id}</c> address answers the same <c>subscription_not_found</c>
        /// a row outside the caller's reach does - which neither writes anything nor leaks whether
        /// the row exists. Nothing here reads the identifier or the body.
        /// </remarks>
        [AcceptVerbs("PUT", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        public IActionResult RejectRowMethod([FromRoute] Guid id)
        {
            _ = id;

            return Answer(new ResellerSubscriptionOutcome
            {
                Action = Core.Subscriptions.Enums.ResellerSubscriptionAction.NotFound,
                SubscriptionId = Guid.Empty
            });
        }

        /// <summary>
        /// Which of the patch fields the body actually sent that the reseller may not set.
        /// </summary>
        /// <remarks>
        /// Keyed by the camelCase spelling a body carries, because the refusal is drawn under a
        /// field the client named. A nullable member that is non-null is "sent"; a plan-owned
        /// boolean that is non-null is the same. The plan and owner fields are the fence against a
        /// body that tries to reassign either.
        /// </remarks>
        private static Dictionary<string, string[]> SentForbiddenFields(
            UpdateResellerSubscriptionRequest request)
        {
            var sent = new List<string>(ResellerSubscriptionRules.ForbiddenPatchFields.Count);

            if (request.TariffPlanId is not null)
            {
                sent.Add("tariffPlanId");
            }

            if (request.ClearTariffPlan is not null)
            {
                sent.Add("clearTariffPlan");
            }

            if (request.ExpireAt is not null)
            {
                sent.Add("expireAt");
            }

            if (request.MaxConnections is not null)
            {
                sent.Add("maxConnections");
            }

            if (request.ClearMaxConnections is not null)
            {
                sent.Add("clearMaxConnections");
            }

            if (request.OutputFormats is not null)
            {
                sent.Add("outputFormats");
            }

            if (request.BouquetIds is not null)
            {
                sent.Add("bouquetIds");
            }

            if (request.IsRestreamer is not null)
            {
                sent.Add("isRestreamer");
            }

            if (request.IsStbLock is not null)
            {
                sent.Add("isStbLock");
            }

            if (request.IsCountryLock is not null)
            {
                sent.Add("isCountryLock");
            }

            if (request.IsTrial is not null)
            {
                sent.Add("isTrial");
            }

            if (request.IsIspLock is not null)
            {
                sent.Add("isIspLock");
            }

            if (request.ResellerId is not null)
            {
                sent.Add("resellerId");
            }

            if (request.OwnerId is not null)
            {
                sent.Add("ownerId");
            }

            if (request.OwnerUsername is not null)
            {
                sent.Add("ownerUsername");
            }

            return ResellerSubscriptionRules.RefusedPatchFields(sent);
        }

        /// <summary>Reads a status filter, recording a value that names no member.</summary>
        private static Core.Subscriptions.Enums.SubscriptionStatus? ParseStatus(
            string? value,
            Dictionary<string, string[]> errors)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var parsed = ResellerSubscriptionTextParser.ParseStatus(value);

            if (parsed is null)
            {
                errors["status"] = [ResellerSubscriptionTextParser.StatusHint];
            }

            return parsed;
        }

        /// <summary>Turns the service's answer into the status and body a client is told.</summary>
        private static IActionResult Answer(ResellerSubscriptionOutcome outcome)
        {
            var (status, body) = ResellerSubscriptionResponses.Describe(outcome);

            return new ObjectResult(body) { StatusCode = status };
        }

        private static ResellerSubscriptionItemResponse ToItemResponse(SubscriptionListItem item) => new()
        {
            Id = item.Id.ToString(),
            UserId = item.UserId.ToString(),
            Username = item.Username,
            OwnerBlocked = item.OwnerBlocked,
            TariffPlanId = item.TariffPlanId?.ToString(),
            TariffPlanName = item.TariffPlanName,
            TariffPlanDurationValue = item.TariffPlanDurationValue,
            TariffPlanDurationUnit = item.TariffPlanDurationUnit is { } unit
                ? TariffPlanTextParser.NameOf(unit)
                : null,
            TariffPlanCost = item.TariffPlanCost,
            CreatedAt = item.CreatedAt,
            ExpireAt = item.ExpireAt,
            IsTrial = item.IsTrial,
            Status = ResellerSubscriptionTextParser.NameOf(item.Status),
            MaxConnections = item.MaxConnections,
            ActiveConnectionCount = item.ActiveConnectionCount,
            PlaylistId = item.PlaylistId,
            MagMac = item.MagMac,
            Enigma2Mac = item.Enigma2Mac,
            SupportsPlaylist = item.SupportsPlaylist,
            SupportsMag = item.SupportsMag,
            SupportsEnigma2 = item.SupportsEnigma2,
            OutputFormats = SubscriptionTextParser.NameOf(item.OutputFormats)
        };

        private static ResellerSubscriptionDetailResponse ToDetailResponse(SubscriptionDetail detail) => new()
        {
            Id = detail.Id.ToString(),
            UserId = detail.UserId.ToString(),
            Username = detail.Username,
            PlaylistId = detail.PlaylistId,
            ExpireAt = detail.ExpireAt,
            TariffPlanId = detail.TariffPlanId?.ToString(),
            TariffPlanName = detail.TariffPlanName,
            PreferredServerId = detail.PreferredServerId?.ToString(),
            PreferredServerName = detail.PreferredServerName,
            Status = ResellerSubscriptionTextParser.NameOf(detail.Status),
            MaxConnections = detail.MaxConnections,
            IsRestreamer = detail.IsRestreamer,
            IpWhitelist = detail.IpWhitelist,
            UserAgentWhitelist = detail.UserAgentWhitelist,
            IsIspLock = detail.IsIspLock,
            IsCountryLock = detail.IsCountryLock,
            IsTrial = detail.IsTrial,
            OutputFormats = ResellerSubscriptionTextParser.NameOf(detail.OutputFormats),
            MagMac = detail.MagMac,
            IsStbLock = detail.IsStbLock,
            Enigma2Mac = detail.Enigma2Mac,
            BouquetIds = detail.BouquetIds.Select(id => id.ToString()).ToList(),
            CreatedAt = detail.CreatedAt,
            Derived = detail.Derived is null
                ? null
                : new ResellerSubscriptionDerivedResponse
                {
                    MaxConnections = detail.Derived.MaxConnections,
                    IsRestreamer = detail.Derived.IsRestreamer,
                    OutputFormats = ResellerSubscriptionTextParser.NameOf(detail.Derived.OutputFormats),
                    IsStbLock = detail.Derived.IsStbLock,
                    IsCountryLock = detail.Derived.IsCountryLock,
                    IsTrial = detail.Derived.IsTrial,
                    SupportsPlaylist = detail.Derived.SupportsPlaylist,
                    SupportsMag = detail.Derived.SupportsMag,
                    SupportsEnigma2 = detail.Derived.SupportsEnigma2,
                    BouquetIds = detail.Derived.BouquetIds.Select(id => id.ToString()).ToList()
                }
        };
    }
}
