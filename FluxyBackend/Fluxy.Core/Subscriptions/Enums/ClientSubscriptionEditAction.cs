namespace Fluxy.Core.Subscriptions.Enums
{
    /// <summary>
    /// How one client subscription edit ended.
    /// </summary>
    public enum ClientSubscriptionEditAction
    {
        /// <summary>The write was accepted, including an unchanged no-op.</summary>
        Updated,

        /// <summary>No subscription answers to that identifier, or it belongs to another account.</summary>
        NotFound,

        /// <summary>One of the values did not pass validation; which one is in the errors.</summary>
        Invalid,

        /// <summary>Another subscription already holds that playlist id or MAC.</summary>
        AlreadyExists
    }
}
