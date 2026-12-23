namespace Fluxy.Core.Subscriptions.Enums
{
    /// <summary>
    /// Why a client may or may not replace one service identifier on a subscription.
    /// </summary>
    public enum ClientIdentifierEditReason
    {
        /// <summary>The service is present, the row has a plan, and the plan supports the service.</summary>
        Editable,

        /// <summary>The subscription does not carry the service, and adding one is not allowed.</summary>
        ServiceAbsent,

        /// <summary>The subscription has no attached tariff plan.</summary>
        PlanMissing,

        /// <summary>The attached tariff plan does not support the service.</summary>
        PlanNotSupported
    }
}
