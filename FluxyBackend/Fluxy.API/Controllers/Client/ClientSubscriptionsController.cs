using System.Text.Json;
using Fluxy.API.Contracts.ClientSubscriptions;
using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.Subscriptions;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Subscriptions.Commands;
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
    /// The caller's own subscriptions: a list, a detail, one bounded replacement/edit PATCH and a
    /// playlist-id mint that writes nothing, all narrowed to <c>subscriptions.user_id = subject</c>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The subject comes from the token and the owner is forced.</b> An <c>ownerId</c>,
    /// <c>creatorId</c> or <c>resellerId</c> in the query is not a parameter and is ignored, so
    /// no query value can widen the page past the caller's own rows. A foreign row and a missing
    /// row answer the same <c>404 subscription_not_found</c>.
    /// </para>
    /// <para>
    /// <b>The write surface is one PATCH on a row and the playlist-id mint.</b> Only
    /// <c>PATCH {id:guid}</c> and <c>POST playlist-id</c> are declared beyond the two GET routes.
    /// The PATCH accepts only eight fields: replace an existing service identifier when the plan
    /// supports that service, keep/clear/replace the two allowlists, set or clear the preferred
    /// server, or toggle the stored provider lock. The mint answers a freshly generated playlist
    /// id and writes no subscription. Every other collection method, bulk, prolong and per-row
    /// non-PATCH path answers <c>405 method_not_allowed</c> through explicit fences that read no
    /// body, no identifier and perform no database work.
    /// </para>
    /// <para>
    /// <b>Every write is CSRF first, then ownership and then body rules.</b> A foreign or missing
    /// row answers 404 before a forbidden or malformed field is judged; the success and refusal
    /// bodies carry no-store.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("client/subscriptions")]
    [Authorize(Policy = AuthenticationExtensions.ClientPolicy)]
    [Produces("application/json")]
    public sealed class ClientSubscriptionsController : ApiControllerBase
    {
        private const string SortByHint = "The sort field must be one of: createdAt, expireAt.";

        private const string SortOrderHint = "The sort order must be either asc or desc.";

        private const string StatusHint =
            "The status must be one of: active, trial, blocked, expired.";

        private readonly IClientSubscriptionService _subscriptions;
        private readonly ISubscriptionConnectionResetService _connectionReset;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientSubscriptionsController"/> class.
        /// </summary>
        /// <param name="subscriptions">Service that reads the caller's own rows.</param>
        /// <param name="connectionReset">Service that resets the active connections of one owned row.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the refusals worth remembering are reported to.</param>
        public ClientSubscriptionsController(
            IClientSubscriptionService subscriptions,
            ISubscriptionConnectionResetService connectionReset,
            IAntiforgery antiforgery,
            ILogger<ClientSubscriptionsController> logger)
            : base(antiforgery, logger)
        {
            _subscriptions = subscriptions;
            _connectionReset = connectionReset;
        }

        /// <summary>Reports one page of the caller's own subscriptions.</summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many subscriptions one page holds.</param>
        /// <param name="search">Substring of the playlist id or either MAC, or null.</param>
        /// <param name="status">Computed state to keep, or null for every state.</param>
        /// <param name="sortBy">Column to order by; <c>createdAt</c> when absent.</param>
        /// <param name="sortOrder">Direction; <c>desc</c> when absent.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>200 with one page, or 400 naming the broken parameters.</returns>
        [HttpGet]
        [ProducesResponseType<ClientSubscriptionPageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GetSubscriptions(
            [FromQuery] int page = 1,
            [FromQuery] int pageSize = SubscriptionLimits.DefaultPageSize,
            [FromQuery] string? search = null,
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

            var field = SubscriptionTextParser.ParseSortField(sortBy);
            var order = SubscriptionTextParser.ParseSortOrder(sortOrder);

            SubscriptionStatus? wantedStatus = null;

            if (!string.IsNullOrWhiteSpace(status))
            {
                wantedStatus = SubscriptionTextParser.ParseStatus(status);

                if (wantedStatus is null)
                {
                    errors["status"] = [StatusHint];
                }
            }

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

            var list = await _subscriptions.GetPageAsync(
                subject,
                page,
                pageSize,
                search,
                wantedStatus,
                field!.Value,
                order!.Value,
                cancellationToken);

            return Ok(new ClientSubscriptionPageResponse
            {
                Items = list.Items.Select(ToItemResponse).ToList(),
                Total = list.Total,
                Page = list.Page,
                PageSize = list.PageSize
            });
        }

        /// <summary>Reports one of the caller's own subscriptions in full.</summary>
        /// <param name="id">Identifier of the subscription, in the path.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with the detail, or 404 <c>subscription_not_found</c> for a row that does not
        /// exist and for one that belongs to another account alike.
        /// </returns>
        [HttpGet("{id:guid}")]
        [ProducesResponseType<ClientSubscriptionDetailResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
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
                ? ApiResults.NotFound(
                    "subscription_not_found",
                    "There is no subscription with that identifier.")
                : Ok(ToDetailResponse(detail));
        }

        /// <summary>
        /// Replaces existing service identifiers and/or edits the two allowlists, the preferred
        /// server and the stored provider lock on one of the caller's own subscriptions.
        /// </summary>
        /// <param name="id">Identifier of the subscription, in the path.</param>
        /// <param name="body">Raw top-level JSON; only the eight exact property names are accepted.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 <c>subscription_updated</c> (including an unchanged no-op), 400
        /// <c>validation_failed</c> with canonical camelCase field errors, 400 <c>csrf_invalid</c>
        /// before ownership, 404 <c>subscription_not_found</c> for foreign and missing rows alike,
        /// or 409 <c>subscription_already_exists</c> keyed by the duplicated field. Every answer
        /// is marked <c>Cache-Control: no-store</c>.
        /// </returns>
        /// <remarks>
        /// Order is structural: the antiforgery pair is checked first, then the owned row is read
        /// (a foreign or missing row answers 404 before any body field is judged), then the raw
        /// top-level JSON property names are checked against the exact eight-field allowlist
        /// (<c>playlistId</c>, <c>magMac</c>, <c>enigma2Mac</c>, <c>ipWhitelist</c>,
        /// <c>userAgentWhitelist</c>, <c>preferredServerId</c>, <c>clearPreferredServer</c>,
        /// <c>isIspLock</c>); every other property, including case variants, unknown/immutable
        /// names (such as <c>isCountryLock</c> and <c>isStbLock</c>), null-valued forbidden
        /// properties and exact duplicate allowed keys is refused by canonical camelCase name
        /// without duplicate-key collisions. Only then is the bounded command handed to the
        /// service, which re-checks ownership and every rule on every write. A body that both sets
        /// and clears the preferred server is refused <c>400 validation_failed</c>.
        /// </remarks>
        [HttpPatch("{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status403Forbidden)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status404NotFound)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status409Conflict)]
        public async Task<IActionResult> UpdateSubscription(
            [FromRoute] Guid id,
            [FromBody] JsonElement body,
            CancellationToken cancellationToken)
        {
            NoStore();

            if (await RejectsCsrfAsync() is { } csrfFailure)
            {
                return csrfFailure;
            }

            if (User.UserId() is not { } subject)
            {
                return ApiResults.Anonymous();
            }

            // Ownership before any body rule: a foreign row and a missing row are the same 404
            // even when the body carries forbidden or malformed fields.
            var owned = await _subscriptions.GetAsync(subject, id, cancellationToken);

            if (owned is null)
            {
                return ApiResults.NotFound(
                    "subscription_not_found",
                    "There is no subscription with that identifier.");
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var patch = ClientSubscriptionPatchParser.Parse(body, errors);

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            var outcome = await _subscriptions.UpdateAsync(
                subject,
                id,
                patch,
                cancellationToken);

            var (status, responseBody) = ClientSubscriptionResponses.Describe(outcome);

            return new ObjectResult(responseBody) { StatusCode = status };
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
        /// The class carries the client role policy with no stacked permission; ownership is
        /// narrowed in the reset service by <c>UserId == subject</c>. Per-connection kill remains
        /// a 405 fence on the connection-log resource; reset-all lives on the subscription.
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
                resellerId: null,
                ownerId: subject,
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
        /// <returns>200 with a fresh 32-character lower-case hexadecimal identifier, marked no-store.</returns>
        /// <remarks>
        /// A recorded departure from the REST shape of the resource, the one the admin and reseller
        /// generators record: it mints a value rather than writing a resource, because the settings
        /// screen shows the generated identifier and asks before replacing the stored one. It
        /// requires the antiforgery pair and writes no subscription row.
        /// </remarks>
        [HttpPost("playlist-id")]
        [ProducesResponseType<ClientSubscriptionPlaylistIdResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> GeneratePlaylistId(CancellationToken cancellationToken)
        {
            NoStore();

            if (await RejectsCsrfAsync() is { } csrfFailure)
            {
                return csrfFailure;
            }

            if (User.UserId() is null)
            {
                return ApiResults.Anonymous();
            }

            return Ok(new ClientSubscriptionPlaylistIdResponse
            {
                PlaylistId = await _subscriptions.GeneratePlaylistIdAsync(cancellationToken)
            });
        }

        /// <summary>Answers <c>405</c> to every collection method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the bulk path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "bulk")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectBulkMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method other than POST on the playlist-id generator path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "PUT", "PATCH", "DELETE", Route = "playlist-id")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectPlaylistIdMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every per-row method the resource does not own.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("POST", "PUT", "DELETE", Route = "{id:guid}")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectRowMethod() => ApiResults.MethodNotAllowed();

        /// <summary>Answers <c>405</c> to every method on the prolongation path.</summary>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        [AcceptVerbs("GET", "POST", "PUT", "PATCH", "DELETE", Route = "{id:guid}/prolong")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectProlongMethod() => ApiResults.MethodNotAllowed();

        private static ClientSubscriptionItemResponse ToItemResponse(SubscriptionListItem item) => new()
        {
            Id = item.Id.ToString(),
            TariffPlanName = item.TariffPlanName,
            ExpireAt = item.ExpireAt,
            Status = SubscriptionTextParser.NameOf(item.Status),
            MaxConnections = item.MaxConnections,
            ActiveConnectionCount = item.ActiveConnectionCount,
            PlaylistId = item.PlaylistId,
            MagMac = item.MagMac,
            Enigma2Mac = item.Enigma2Mac,
            HasPlan = item.TariffPlanId != null,
            SupportsPlaylist = item.SupportsPlaylist,
            SupportsMag = item.SupportsMag,
            SupportsEnigma2 = item.SupportsEnigma2,
            OutputFormats = SubscriptionTextParser.NameOf(item.OutputFormats)
        };

        private static ClientSubscriptionDetailResponse ToDetailResponse(
            ClientSubscriptionDetail clientDetail)
        {
            var detail = clientDetail.Subscription;

            return new ClientSubscriptionDetailResponse
            {
                Id = detail.Id.ToString(),
                TariffPlanName = detail.TariffPlanName,
                ExpireAt = detail.ExpireAt,
                Status = SubscriptionTextParser.NameOf(detail.Status),
                PlaylistId = detail.PlaylistId,
                MagMac = detail.MagMac,
                Enigma2Mac = detail.Enigma2Mac,
                IpWhitelist = detail.IpWhitelist.ToList(),
                UserAgentWhitelist = detail.UserAgentWhitelist.ToList(),
                PreferredServerId = detail.PreferredServerId?.ToString(),
                PreferredServerName = detail.PreferredServerName,
                IsIspLock = detail.IsIspLock,
                IdentifierEditing = ToEditingResponse(clientDetail.IdentifierEditing)
            };
        }

        private static ClientIdentifierEditingResponse ToEditingResponse(
            ClientIdentifierEditing editing) => new()
        {
            Playlist = ToCapabilityResponse(editing.Playlist),
            Mag = ToCapabilityResponse(editing.Mag),
            Enigma2 = ToCapabilityResponse(editing.Enigma2)
        };

        private static ClientIdentifierEditCapabilityResponse ToCapabilityResponse(
            ClientIdentifierEditCapability capability) => new()
        {
            Editable = capability.Editable,
            Reason = ReasonOf(capability.Reason)
        };

        private static string ReasonOf(ClientIdentifierEditReason reason) => reason switch
        {
            ClientIdentifierEditReason.Editable => "editable",
            ClientIdentifierEditReason.ServiceAbsent => "service_absent",
            ClientIdentifierEditReason.PlanMissing => "plan_missing",
            ClientIdentifierEditReason.PlanNotSupported => "plan_not_supported",
            _ => throw new ArgumentOutOfRangeException(
                nameof(reason),
                reason,
                "Unknown client identifier edit reason.")
        };
    }
}
