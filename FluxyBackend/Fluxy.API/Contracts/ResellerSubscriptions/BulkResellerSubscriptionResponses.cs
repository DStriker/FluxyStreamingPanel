using Fluxy.Core.Subscriptions.Outcomes;

namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// The one place a <see cref="BulkResellerSubscriptionOutcome"/> becomes the per-row body, and
    /// the row codes come from the very table the single-row endpoint reads.
    /// </summary>
    /// <remarks>
    /// Nothing here decides what a row's code means. Each entry is answered by
    /// <see cref="ResellerSubscriptionResponses.DescribeItem"/>, the same call the addressed
    /// endpoint makes, so a bulk run and a single request spell the same fact the same way. The
    /// only new thing is the shape around them: counts, and the per-row <c>creditsCharged</c>.
    /// </remarks>
    public static class BulkResellerSubscriptionResponses
    {
        /// <summary>Body for a run over subscriptions.</summary>
        /// <param name="outcome">What the service reported, one entry per identifier.</param>
        public static BulkResellerSubscriptionResponse Describe(BulkResellerSubscriptionOutcome outcome)
        {
            var items = outcome.Items
                .Select(item =>
                {
                    var (status, body) = ResellerSubscriptionResponses.DescribeItem(
                        new ResellerSubscriptionOutcome
                        {
                            Action = item.Action,
                            SubscriptionId = item.SubscriptionId,
                            Errors = item.Errors,
                            Cost = item.CreditsCharged
                        });

                    return new BulkResellerSubscriptionItemResponse
                    {
                        Id = item.SubscriptionId.ToString(),

                        // Read off the status the single-row table produced, so "what a client
                        // counts as a success" lives in the one place the statuses are decided.
                        Ok = status < 400,
                        Code = body.Code,
                        Message = body.Message,
                        Errors = body.Errors,
                        CreditsCharged = item.CreditsCharged
                    };
                })
                .ToList();

            var succeeded = items.Count(item => item.Ok);

            return new BulkResellerSubscriptionResponse
            {
                Code = ResellerSubscriptionResponses.BulkCompletedCode,
                Message = $"{succeeded} of {items.Count} subscriptions changed.",
                Succeeded = succeeded,
                Failed = items.Count - succeeded,
                Items = items
            };
        }
    }
}
