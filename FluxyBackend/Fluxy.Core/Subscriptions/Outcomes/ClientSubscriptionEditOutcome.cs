using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Core.Subscriptions.Outcomes
{
    /// <summary>
    /// The outcome of one client subscription edit: what happened, which row it was about, and
    /// the rejected fields when the input was the problem.
    /// </summary>
    public sealed record ClientSubscriptionEditOutcome
    {
        /// <summary>How the edit ended.</summary>
        public required ClientSubscriptionEditAction Action { get; init; }

        /// <summary>Subscription the edit was about.</summary>
        public Guid SubscriptionId { get; init; }

        /// <summary>Rejected fields, keyed by the C# property name the transport camel-cases.</summary>
        public IReadOnlyDictionary<string, string[]>? Errors { get; init; }
    }
}
