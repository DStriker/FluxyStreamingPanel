using Fluxy.API.Contracts.Common;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Outcomes;
using Microsoft.AspNetCore.Http;

namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>
    /// The one place a <see cref="ClientSubscriptionEditAction"/> becomes an HTTP status and a code.
    /// </summary>
    /// <remarks>
    /// The codes reuse the subscription surface's established vocabulary
    /// (<c>subscription_updated</c>, <c>subscription_not_found</c>,
    /// <c>subscription_already_exists</c>, <c>validation_failed</c>) so existing clients branch on
    /// the same words.
    /// </remarks>
    public static class ClientSubscriptionResponses
    {
        /// <summary>Code reported after a write or an unchanged no-op.</summary>
        public const string UpdatedCode = "subscription_updated";

        /// <summary>Code reported when no owned subscription answers to the identifier.</summary>
        public const string NotFoundCode = "subscription_not_found";

        /// <summary>Code reported when another subscription holds the playlist id or MAC.</summary>
        public const string AlreadyExistsCode = "subscription_already_exists";

        /// <summary>Turns the service's answer into the status and body a client is told.</summary>
        /// <param name="outcome">What the service reported.</param>
        public static (int Status, MessageResponse Body) Describe(ClientSubscriptionEditOutcome outcome)
        {
            var (status, code, message) = outcome.Action switch
            {
                ClientSubscriptionEditAction.Updated =>
                    (StatusCodes.Status200OK, UpdatedCode, "The subscription has been updated."),
                ClientSubscriptionEditAction.NotFound =>
                    (StatusCodes.Status404NotFound,
                        NotFoundCode,
                        "There is no subscription with that identifier."),
                ClientSubscriptionEditAction.AlreadyExists =>
                    (StatusCodes.Status409Conflict,
                        AlreadyExistsCode,
                        "Another subscription already holds that playlist id or device address."),
                ClientSubscriptionEditAction.Invalid =>
                    (StatusCodes.Status400BadRequest,
                        "validation_failed",
                        "Some of the values you entered are not valid."),
                _ => throw new ArgumentOutOfRangeException(
                    nameof(outcome),
                    outcome.Action,
                    "Unknown client subscription edit outcome.")
            };

            return (status, new MessageResponse
            {
                Code = code,
                Message = message,
                Errors = FieldErrorKeys.FromPropertyNames(outcome.Errors)
            });
        }
    }
}
