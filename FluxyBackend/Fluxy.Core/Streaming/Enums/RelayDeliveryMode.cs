namespace Fluxy.Core.Streaming.Enums
{
    /// <summary>
    /// How a visible target is delivered: relayed bytes, a redirect, or deferred to a later phase.
    /// </summary>
    public enum RelayDeliveryMode
    {
        /// <summary>The installation relays the source bytes to the client.</summary>
        Relay = 1,

        /// <summary>The installation answers a 302 to the first configured source.</summary>
        Redirect = 2,

        /// <summary>Recognized but deferred to P3b; refused without a connection or stream problem.</summary>
        Deferred = 3
    }
}
