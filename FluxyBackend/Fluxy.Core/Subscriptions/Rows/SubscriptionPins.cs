namespace Fluxy.Core.Subscriptions.Rows
{
    /// <summary>
    /// The effective country and provider pins read back after a conditional pin operation.
    /// </summary>
    public sealed record SubscriptionPins
    {
        /// <summary>Country code currently pinned, or null.</summary>
        public string? CountryCode { get; init; }

        /// <summary>Provider currently pinned, or null.</summary>
        public string? Isp { get; init; }
    }
}
