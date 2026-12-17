namespace Fluxy.Core.Subscriptions.Enums
{
    /// <summary>
    /// How a reseller operation on one subscription ended.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Deliberately a second vocabulary rather than a growth of <see cref="SubscriptionAction"/>:
    /// an administrator's row never spends credit, so the admin enum has no
    /// <see cref="InsufficientCredits"/> member and is not widened here. The two enums agree on
    /// the words they share, which is what lets the transport spell one fact once.
    /// </para>
    /// <para>
    /// The service knows only these words. Which of them is a 201, which a 402 and which a 404 is
    /// the transport's answer, stated beside the response table in the API layer.
    /// </para>
    /// </remarks>
    public enum ResellerSubscriptionAction
    {
        /// <summary>The subscription was issued and, when it cost anything, charged.</summary>
        Created,

        /// <summary>The change was written to the row.</summary>
        Updated,

        /// <summary>The period was extended and, when it cost anything, charged.</summary>
        Prolonged,

        /// <summary>No subscription answers to that identifier, or it belongs to another reseller.</summary>
        NotFound,

        /// <summary>Another subscription already holds that playlist id or MAC.</summary>
        AlreadyExists,

        /// <summary>One of the values did not pass validation; which one is in the errors.</summary>
        Invalid,

        /// <summary>The plan costs more credits than the caller's balance holds.</summary>
        InsufficientCredits
    }
}
