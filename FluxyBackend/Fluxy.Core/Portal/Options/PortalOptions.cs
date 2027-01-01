namespace Fluxy.Core.Portal.Options
{
    /// <summary>
    /// Deployment configuration of the Stalker portal session store.
    /// </summary>
    /// <remarks>
    /// Bound from the <c>Portal</c> section. <see cref="TokenTtlMinutes"/> is the sliding lifetime
    /// of one portal session in Redis: every successful profile or action refreshes it, and a
    /// session that has been idle for longer lapses on its own. The default is 24 hours.
    /// </remarks>
    public sealed class PortalOptions
    {
        /// <summary>Name of the configuration section these options bind from.</summary>
        public const string SectionName = "Portal";

        /// <summary>Smallest accepted sliding session lifetime in minutes.</summary>
        public const int MinTokenTtlMinutes = 1;

        /// <summary>Largest accepted sliding session lifetime in minutes (365 days).</summary>
        public const int MaxTokenTtlMinutes = 525600;

        /// <summary>Sliding portal session lifetime in minutes; defaults to 1440 (24 hours).</summary>
        public int TokenTtlMinutes { get; set; } = 1440;

        /// <summary>
        /// Sliding session lifetime clamped to the safe range, so an extreme configured value can
        /// never overflow <see cref="TimeSpan"/> construction.
        /// </summary>
        public TimeSpan TokenTtl => TimeSpan.FromMinutes(
            Math.Clamp(TokenTtlMinutes, MinTokenTtlMinutes, MaxTokenTtlMinutes));
    }
}
