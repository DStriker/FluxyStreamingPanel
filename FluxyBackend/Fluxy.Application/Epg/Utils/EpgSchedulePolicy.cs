namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// The pure due rule for one guide source: daily at a local time in a configured zone, or
    /// once per elapsed interval, decided from the stored <c>last_epg_updated_at</c> alone.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The policy holds no state and reads no options object, so a test can pin every boundary
    /// without binding configuration. A source with no mode configured is never due and never
    /// throws - that combination can only reach the policy while the scheduler is disabled.
    /// </para>
    /// <para>
    /// A failed refresh leaves <c>last_epg_updated_at</c> alone, so the source stays due on the
    /// next tick and retries. A completed refresh stamps the sweep's instant, so a restart
    /// before the next scheduled moment does not repeat the work.
    /// </para>
    /// <para>
    /// Daily mode is DST-safe. A local time inside a spring-forward gap advances to the first
    /// valid local instant after the gap; an ambiguous fall-back time takes the earlier UTC
    /// occurrence, which is the one with the larger offset.
    /// </para>
    /// </remarks>
    public static class EpgSchedulePolicy
    {
        /// <summary>
        /// Whether a source is due to be refreshed at the given instant.
        /// </summary>
        /// <param name="nowUtc">The current instant, in UTC.</param>
        /// <param name="lastUpdatedAt">When the source was last refreshed, or null.</param>
        /// <param name="timeZone">Resolved zone the daily time is evaluated in.</param>
        /// <param name="refreshTime">Daily local refresh time, or null for interval mode.</param>
        /// <param name="refreshInterval">Elapsed interval, or null for daily mode.</param>
        public static bool IsDue(
            DateTimeOffset nowUtc,
            DateTimeOffset? lastUpdatedAt,
            TimeZoneInfo timeZone,
            TimeOnly? refreshTime,
            TimeSpan? refreshInterval)
        {
            if (refreshTime is { } time)
            {
                return IsDailyDue(nowUtc, lastUpdatedAt, timeZone, time);
            }

            if (refreshInterval is { } interval && interval > TimeSpan.Zero)
            {
                return lastUpdatedAt is null || nowUtc - lastUpdatedAt.Value >= interval;
            }

            return false;
        }

        private static bool IsDailyDue(
            DateTimeOffset nowUtc,
            DateTimeOffset? lastUpdatedAt,
            TimeZoneInfo timeZone,
            TimeOnly time)
        {
            var localNow = TimeZoneInfo.ConvertTime(nowUtc, timeZone);
            var localDate = DateOnly.FromDateTime(localNow.DateTime);
            var localWallTime = DateTime.SpecifyKind(
                localDate.ToDateTime(time),
                DateTimeKind.Unspecified);
            var scheduledUtc = ToUtc(localWallTime, timeZone);

            return nowUtc >= scheduledUtc
                && (lastUpdatedAt is null || lastUpdatedAt.Value < scheduledUtc);
        }

        /// <summary>
        /// Converts a local wall-clock time to UTC with the documented gap and ambiguity rules.
        /// </summary>
        private static DateTimeOffset ToUtc(DateTime localWallTime, TimeZoneInfo timeZone)
        {
            if (timeZone.IsInvalidTime(localWallTime))
            {
                // Advance past the gap to its first valid local minute. Normal gaps are under a
                // couple of hours; the bound also covers a date skipped entirely by a zone.
                var maximumSteps = TimeSpan.FromDays(2).TotalMinutes;
                var candidate = localWallTime;

                for (var step = 0;
                    step < maximumSteps && timeZone.IsInvalidTime(candidate);
                    step++)
                {
                    candidate = candidate.AddMinutes(1);
                }

                localWallTime = candidate;
            }

            var offset = timeZone.IsAmbiguousTime(localWallTime)
                ? timeZone.GetAmbiguousTimeOffsets(localWallTime).Max()
                : timeZone.GetUtcOffset(localWallTime);

            return new DateTimeOffset(localWallTime, offset).ToUniversalTime();
        }
    }
}
