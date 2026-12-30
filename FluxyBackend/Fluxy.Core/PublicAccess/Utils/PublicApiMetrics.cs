using System.Diagnostics.Metrics;

namespace Fluxy.Core.PublicAccess.Utils
{
    /// <summary>
    /// The process-wide meter for the public-API guard, throttle, ban, firewall and journal.
    /// </summary>
    /// <remarks>
    /// Failures on the enforcement path are observable twice: a structured log line for an
    /// operator reading the log, and a counter here for a dashboard or alert. The counters are
    /// deliberately static so every scoped service reports to the same instrument.
    /// </remarks>
    public static class PublicApiMetrics
    {
        /// <summary>The meter all public-API enforcement instruments belong to.</summary>
        public static Meter Meter { get; } = new("Fluxy.PublicApi");

        /// <summary>Counts journal write failures on the best-effort failure recorder.</summary>
        public static Counter<long> FailureRecordFailures { get; } =
            Meter.CreateCounter<long>("fluxy.publicapi.failure_record_failures");

        /// <summary>Counts blacklist read failures that were failed open.</summary>
        public static Counter<long> BlacklistReadFailures { get; } =
            Meter.CreateCounter<long>("fluxy.publicapi.blacklist_read_failures");

        /// <summary>Counts throttle store failures that were failed closed.</summary>
        public static Counter<long> ThrottleStoreFailures { get; } =
            Meter.CreateCounter<long>("fluxy.publicapi.throttle_store_failures");

        /// <summary>Counts automatic ban write failures.</summary>
        public static Counter<long> BanFailures { get; } =
            Meter.CreateCounter<long>("fluxy.publicapi.ban_failures");

        /// <summary>Counts host-firewall add/list/remove failures.</summary>
        public static Counter<long> FirewallFailures { get; } =
            Meter.CreateCounter<long>("fluxy.publicapi.firewall_failures");

        /// <summary>Counts GeoIP lookups that answered unknown while a lock or ISP blacklist needed one.</summary>
        public static Counter<long> GeoIpUnavailable { get; } =
            Meter.CreateCounter<long>("fluxy.publicapi.geoip_unavailable");

        /// <summary>Counts requests refused by the guard, by reason wire name.</summary>
        public static Counter<long> Refusals { get; } =
            Meter.CreateCounter<long>("fluxy.publicapi.refusals");
    }
}
