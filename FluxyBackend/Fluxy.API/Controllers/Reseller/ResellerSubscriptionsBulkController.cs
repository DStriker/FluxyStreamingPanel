using Fluxy.API.Contracts.Common;
using Fluxy.API.Contracts.ResellerSubscriptions;
using Fluxy.API.Controllers.Support;
using Fluxy.API.Extensions;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.Utils;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Fluxy.API.Controllers.Reseller
{
    /// <summary>
    /// The collective operations on the caller's own subscriptions, split from
    /// <see cref="ResellerSubscriptionsController"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The seam is the shape of the request and of the answer, not the number of lines: a bulk
    /// request names a set a table assembled on screen and answers with a per-identifier report,
    /// where the rest of the resource answers one outcome for one row. The route is
    /// <c>POST /reseller/subscriptions/bulk</c>.
    /// </para>
    /// <para>
    /// <b>Exactly six actions are accepted.</b> <c>prolong</c>, <c>change-server</c>,
    /// <c>clear-server</c>, <c>delete-playlist</c>, <c>delete-mag</c> and <c>delete-enigma2</c> are
    /// the allowlist; <c>change-tariff</c>, <c>change-creator</c>, <c>delete</c> and
    /// <c>block-owner</c> are refused by name before any row is read. Every id is ownership-checked
    /// by the single-row service, so a foreign id answers in its own entry rather than failing the
    /// whole request.
    /// </para>
    /// <para>
    /// <b>A mixed selection answers 200 with per-row verdicts.</b> What happened to a particular
    /// row is stated in its entry with the same code the addressed endpoint gives, plus the
    /// <c>creditsCharged</c> a prolong pays. A row the caller cannot pay for is
    /// <c>insufficient_credits</c> in that row and the rest continue - which is why the reseller
    /// item is its own shape rather than the admin one.
    /// </para>
    /// </remarks>
    [ApiController]
    [Route("reseller/subscriptions/bulk")]
    [Authorize(Policy = AuthenticationExtensions.ResellerPolicy)]
    [Produces("application/json")]
    public sealed class ResellerSubscriptionsBulkController : ApiControllerBase
    {
        /// <summary>Sentence a set of identifiers that is not all uuids gets.</summary>
        private const string IdsHint = "Every identifier must be the uuid of a subscription.";

        private readonly IResellerSubscriptionBulkService _subscriptions;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerSubscriptionsBulkController"/> class.
        /// </summary>
        /// <param name="subscriptions">Service that applies the operation to the named rows.</param>
        /// <param name="antiforgery">Service that builds and checks the CSRF token.</param>
        /// <param name="logger">Logger the changes worth remembering are reported to.</param>
        public ResellerSubscriptionsBulkController(
            IResellerSubscriptionBulkService subscriptions,
            IAntiforgery antiforgery,
            ILogger<ResellerSubscriptionsBulkController> logger)
            : base(antiforgery, logger)
        {
            _subscriptions = subscriptions;
        }

        /// <summary>
        /// Applies one of the six reseller operations to every subscription named, and reports how
        /// each one ended.
        /// </summary>
        /// <param name="request">Which operation, over which subscriptions, and the server it names.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// 200 with one entry per identifier, 400 when the body broke a rule on itself (an unknown
        /// or admin-only action, no identifiers, too many, or a missing destination), 401 when the
        /// token carries no account, 403 from the policy on the way in, and 400 <c>csrf_invalid</c>
        /// without the antiforgery pair.
        /// </returns>
        /// <remarks>
        /// <b>The body is validated before any row is read.</b> The six-action allowlist, the
        /// identifier count and the malformed ids are judged first, so a request that is about to
        /// be refused for another reason touches nothing. A malformed id is the transport's refusal;
        /// a valid id that names no row of the caller's is the run's per-row
        /// <c>subscription_not_found</c>.
        /// </remarks>
        [HttpPost]
        [ProducesResponseType<BulkResellerSubscriptionResponse>(StatusCodes.Status200OK)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status400BadRequest)]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status403Forbidden)]
        public async Task<IActionResult> BulkSubscriptions(
            [FromBody] BulkResellerSubscriptionsRequest request,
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

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            var ids = ParseIds(request.Ids, errors);
            var server = ResellerSubscriptionTextParser.ParseIdentifier(
                request.ServerId,
                nameof(BulkResellerSubscriptionsRequest.ServerId),
                errors);

            if (errors.Count > 0)
            {
                return ApiResults.ValidationFailed(errors);
            }

            // The service re-validates the body so the allowlist rule is written once, in the
            // layer that can be unit-tested without a host. Its body refusal names the same field
            // this transport would, so a malformed action reaches the same 400 whichever layer
            // caught it.
            var outcome = await _subscriptions.BulkAsync(
                subject,
                new ResellerBulkSubscriptionOperation
                {
                    Action = request.Action,
                    SubscriptionIds = ids!,
                    ServerId = server
                },
                cancellationToken);

            if (outcome.Errors is { Count: > 0 })
            {
                return ApiResults.ValidationFailed(
                    new Dictionary<string, string[]>(outcome.Errors, StringComparer.Ordinal));
            }

            return Ok(BulkResellerSubscriptionResponses.Describe(outcome));
        }

        /// <summary>
        /// Answers <c>405</c> to every method this collection does not own.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>405 <c>method_not_allowed</c>.</returns>
        /// <remarks>
        /// <b>The fence is the absence of a handler.</b> There is no per-row <c>DELETE</c> on this
        /// collection and no delete operation on the reseller surface at all, so a method other
        /// than <c>POST</c> is answered through the shared status-page envelope. Nothing here reads
        /// the body.
        /// </remarks>
        [AcceptVerbs("GET", "PUT", "PATCH", "DELETE")]
        [ProducesResponseType<MessageResponse>(StatusCodes.Status405MethodNotAllowed)]
        public IActionResult RejectMethod(CancellationToken cancellationToken)
        {
            _ = cancellationToken;

            return StatusCode(
                StatusCodes.Status405MethodNotAllowed,
                new MessageResponse
                {
                    Code = "method_not_allowed",
                    Message = "The method is not allowed for this resource."
                });
        }

        /// <summary>
        /// Turns the identifiers a bulk body sent into the rows they name, or nothing once one is
        /// wrong.
        /// </summary>
        /// <remarks>
        /// An empty list is refused rather than answered with an empty run; the ceiling is
        /// <see cref="SubscriptionBulkLimits.MaxItems"/>; duplicates collapse, because a page
        /// cannot hold the same row twice so a duplicate can only come from a hand-assembled list.
        /// </remarks>
        private static IReadOnlyList<Guid>? ParseIds(
            IReadOnlyList<string>? ids,
            Dictionary<string, string[]> errors)
        {
            if (ids is null || ids.Count is 0)
            {
                errors[nameof(BulkResellerSubscriptionsRequest.Ids)] =
                    ["Select at least one subscription."];
                return null;
            }

            if (ids.Count > SubscriptionBulkLimits.MaxItems)
            {
                errors[nameof(BulkResellerSubscriptionsRequest.Ids)] =
                [$"At most {SubscriptionBulkLimits.MaxItems} subscriptions may be named in one request."];
                return null;
            }

            var parsed = new List<Guid>(ids.Count);

            foreach (var text in ids)
            {
                if (!Guid.TryParse(text, out var id))
                {
                    errors[nameof(BulkResellerSubscriptionsRequest.Ids)] = [IdsHint];
                    return null;
                }

                if (!parsed.Contains(id))
                {
                    parsed.Add(id);
                }
            }

            return parsed;
        }
    }
}
