using Fluxy.API.Contracts.Common;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Outcomes;
using Microsoft.AspNetCore.Http;

namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// The one place a <see cref="ResellerSubscriptionAction"/> becomes an HTTP status and a code.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The service knows nothing about HTTP and this class knows nothing about subscriptions beyond
    /// which word maps to which answer. The codes reuse the admin subscription table's words
    /// (<c>subscription_created</c>, <c>subscription_updated</c>, <c>subscription_not_found</c>, …)
    /// so a client that already branches on one knows the shape of the other; the one code that
    /// does not exist on the admin side is <see cref="InsufficientCreditsCode"/>, because an admin
    /// row never spends credit.
    /// </para>
    /// <para>
    /// <b>402 Payment Required for <see cref="ResellerSubscriptionAction.InsufficientCredits"/>.</b>
    /// A recorded, deliberate status: the request is well-formed and the refusal is about the
    /// account's balance, not about a malformed field, so the client must be able to branch on
    /// "top up and retry" without parsing a field error. It is the same family as the admin
    /// <c>validation_failed</c>/<c>subscription_*</c> set and belongs in the controller remarks and
    /// the feature's departure list.
    /// </para>
    /// </remarks>
    public static class ResellerSubscriptionResponses
    {
        /// <summary>Code reported once a subscription has been issued.</summary>
        public const string CreatedCode = "subscription_created";

        /// <summary>Code reported once a subscription has been changed.</summary>
        public const string UpdatedCode = "subscription_updated";

        /// <summary>Code reported once a subscription's period has been extended.</summary>
        public const string ProlongedCode = "subscription_prolonged";

        /// <summary>Code reported when no subscription answers to that identifier, or it is another's.</summary>
        public const string NotFoundCode = "subscription_not_found";

        /// <summary>Code reported when another subscription holds the playlist id or MAC.</summary>
        public const string AlreadyExistsCode = "subscription_already_exists";

        /// <summary>Code reported when the balance cannot pay for the plan.</summary>
        public const string InsufficientCreditsCode = "insufficient_credits";

        /// <summary>Code reported when an owner name names no account this reseller may sell to.</summary>
        public const string OwnerNotFoundCode = "owner_not_found";

        /// <summary>Code reported when a reseller bulk run was answered for.</summary>
        public const string BulkCompletedCode = "subscriptions_bulk_completed";

        /// <summary>Answer describing <paramref name="outcome"/>.</summary>
        /// <param name="outcome">What the service reported.</param>
        /// <returns>The status, the body, and the rejected fields when the input was the problem.</returns>
        public static (int Status, MessageResponse Body) Describe(ResellerSubscriptionOutcome outcome)
        {
            var (status, code, message) = outcome.Action switch
            {
                ResellerSubscriptionAction.Created =>
                    (StatusCodes.Status201Created, CreatedCode, "The subscription has been created."),

                ResellerSubscriptionAction.Updated =>
                    (StatusCodes.Status200OK, UpdatedCode, "The subscription has been updated."),

                ResellerSubscriptionAction.Prolonged =>
                    (StatusCodes.Status200OK, ProlongedCode, "The subscription has been prolonged."),

                ResellerSubscriptionAction.NotFound =>
                    (StatusCodes.Status404NotFound,
                        NotFoundCode,
                        "There is no subscription with that identifier."),

                ResellerSubscriptionAction.AlreadyExists =>
                    (StatusCodes.Status409Conflict,
                        AlreadyExistsCode,
                        "Another subscription already holds that playlist id or device address."),

                ResellerSubscriptionAction.InsufficientCredits =>
                    (StatusCodes.Status402PaymentRequired,
                        InsufficientCreditsCode,
                        "This account does not have enough credits to pay for that tariff plan."),

                ResellerSubscriptionAction.Invalid =>
                    (StatusCodes.Status400BadRequest,
                        "validation_failed",
                        "Some of the values you entered are not valid."),

                // Unreachable: the service reports nothing outside this enum. Thrown rather than
                // answered as a 200, because a code a client has never seen with a status it was
                // never told to expect is a silent failure somewhere above this line.
                _ => throw new ArgumentOutOfRangeException(
                    nameof(outcome),
                    outcome.Action,
                    "Unknown reseller subscription outcome.")
            };

            return (status, new MessageResponse
            {
                Code = code,
                Message = message,
                Errors = FieldErrorKeys.FromPropertyNames(outcome.Errors)
            });
        }

        /// <summary>
        /// The status, code and sentence one row of a bulk run answers with, reusing the single-row
        /// table so a bulk run and an addressed request spell one fact the same way.
        /// </summary>
        /// <param name="outcome">What the row's operation reported.</param>
        public static (int Status, MessageResponse Body) DescribeItem(ResellerSubscriptionOutcome outcome)
            => Describe(outcome);
    }
}
