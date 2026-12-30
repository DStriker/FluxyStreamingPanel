namespace Fluxy.Core.PublicAccess.Options
{
    /// <summary>
    /// Deployment configuration of the shared public-API guard and its firewall maintenance.
    /// </summary>
    /// <remarks>
    /// Bound from the <c>PublicApi</c> configuration section. <see cref="TrustedProxies"/> lists
    /// the immediate peers whose <c>X-Forwarded-For</c> header is trusted, as IP addresses or
    /// CIDR networks; an empty list means no proxy is trusted.
    /// </remarks>
    public sealed class PublicApiOptions
    {
        /// <summary>Name of the configuration section.</summary>
        public const string SectionName = "PublicApi";

        /// <summary>Default interval of the firewall reconciliation sweep.</summary>
        public const int DefaultFirewallMaintenanceSeconds = 60;

        /// <summary>Immediate proxy peers trusted to supply a client address through X-Forwarded-For.</summary>
        public string[] TrustedProxies { get; set; } = [];

        /// <summary>Seconds between periodic firewall reconciliation sweeps.</summary>
        public int FirewallMaintenanceSeconds { get; set; } = DefaultFirewallMaintenanceSeconds;
    }
}
