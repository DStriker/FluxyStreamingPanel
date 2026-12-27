using Fluxy.Application.Epg.Utils;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The pure due policy: daily in UTC and an IANA zone, DST gaps and ambiguities, interval
    /// boundaries, null timestamps, failed-source retries and the no-mode answer.
    /// </summary>
    public sealed class EpgSchedulePolicyTests
    {
        private static readonly TimeZoneInfo Berlin =
            TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

        private static readonly TimeOnly ThreeAm = new(3, 0);

        [Fact]
        public void DailyUtcWaitsUntilTheScheduledInstantAndThenRunsOnce()
        {
            var scheduled = new DateTimeOffset(2026, 12, 25, 3, 0, 0, TimeSpan.Zero);

            Assert.False(IsDaily(
                scheduled.AddSeconds(-1),
                lastUpdatedAt: null,
                TimeZoneInfo.Utc,
                ThreeAm));

            Assert.True(IsDaily(
                scheduled,
                lastUpdatedAt: null,
                TimeZoneInfo.Utc,
                ThreeAm));

            Assert.False(IsDaily(
                scheduled.AddHours(1),
                lastUpdatedAt: scheduled,
                TimeZoneInfo.Utc,
                ThreeAm));

            Assert.True(IsDaily(
                scheduled,
                lastUpdatedAt: scheduled.AddSeconds(-1),
                TimeZoneInfo.Utc,
                ThreeAm));

            Assert.False(IsDaily(
                scheduled,
                lastUpdatedAt: scheduled.AddSeconds(1),
                TimeZoneInfo.Utc,
                ThreeAm));
        }

        [Fact]
        public void YesterdayOrAnEarlierTodayRefreshDoesNotSuppressTodaysRun()
        {
            var scheduled = new DateTimeOffset(2026, 12, 25, 3, 0, 0, TimeSpan.Zero);

            Assert.True(IsDaily(
                scheduled.AddHours(4),
                lastUpdatedAt: new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero),
                TimeZoneInfo.Utc,
                ThreeAm));

            Assert.True(IsDaily(
                scheduled.AddHours(1),
                lastUpdatedAt: new DateTimeOffset(2026, 12, 24, 23, 55, 0, TimeSpan.Zero),
                TimeZoneInfo.Utc,
                ThreeAm));

            Assert.True(IsDaily(
                new DateTimeOffset(2026, 12, 26, 3, 0, 0, TimeSpan.Zero),
                lastUpdatedAt: scheduled,
                TimeZoneInfo.Utc,
                ThreeAm));
        }

        [Fact]
        public void AnIanaZoneConvertsTheLocalTimeToUtc()
        {
            // 2026-12-25 03:00 Europe/Berlin is 02:00 UTC (winter, +01:00).
            var scheduledUtc = new DateTimeOffset(2026, 12, 25, 2, 0, 0, TimeSpan.Zero);

            Assert.False(IsDaily(
                scheduledUtc.AddSeconds(-1),
                lastUpdatedAt: null,
                Berlin,
                ThreeAm));

            Assert.True(IsDaily(
                scheduledUtc,
                lastUpdatedAt: null,
                Berlin,
                ThreeAm));

            Assert.False(IsDaily(
                new DateTimeOffset(2026, 12, 24, 23, 30, 0, TimeSpan.Zero),
                lastUpdatedAt: new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero),
                Berlin,
                ThreeAm));

            Assert.True(IsDaily(
                scheduledUtc,
                lastUpdatedAt: new DateTimeOffset(2026, 12, 24, 2, 0, 0, TimeSpan.Zero),
                Berlin,
                ThreeAm));
        }

        [Fact]
        public void ASpringForwardGapAdvancesToTheFirstValidLocalInstantAfterIt()
        {
            // 2026-03-29 02:30 does not exist in Europe/Berlin; the first valid local instant
            // after the 02:00-03:00 gap is 03:00 +02:00, which is 01:00 UTC.
            var scheduledUtc = new DateTimeOffset(2026, 3, 29, 1, 0, 0, TimeSpan.Zero);
            var gapTime = new TimeOnly(2, 30);

            Assert.False(IsDaily(
                scheduledUtc.AddSeconds(-1),
                lastUpdatedAt: null,
                Berlin,
                gapTime));

            Assert.True(IsDaily(
                scheduledUtc,
                lastUpdatedAt: null,
                Berlin,
                gapTime));

            Assert.False(IsDaily(
                scheduledUtc,
                lastUpdatedAt: scheduledUtc,
                Berlin,
                gapTime));

            Assert.True(IsDaily(
                scheduledUtc,
                lastUpdatedAt: scheduledUtc.AddSeconds(-1),
                Berlin,
                gapTime));
        }

        [Fact]
        public void AFallBackAmbiguousTimeUsesTheEarlierUtcOccurrence()
        {
            // 2026-10-25 02:30 occurs twice in Europe/Berlin: 00:30 UTC (+02:00) and 01:30 UTC
            // (+01:00). The earlier UTC instant is the one scheduled.
            var scheduledUtc = new DateTimeOffset(2026, 10, 25, 0, 30, 0, TimeSpan.Zero);
            var ambiguousTime = new TimeOnly(2, 30);

            Assert.False(IsDaily(
                scheduledUtc.AddSeconds(-1),
                lastUpdatedAt: null,
                Berlin,
                ambiguousTime));

            Assert.True(IsDaily(
                scheduledUtc,
                lastUpdatedAt: null,
                Berlin,
                ambiguousTime));

            Assert.False(IsDaily(
                new DateTimeOffset(2026, 10, 25, 1, 30, 0, TimeSpan.Zero),
                lastUpdatedAt: scheduledUtc,
                Berlin,
                ambiguousTime));
        }

        [Fact]
        public void IntervalUsesANullLastAndTheGreaterOrEqualBoundary()
        {
            var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
            var interval = TimeSpan.FromMinutes(15);

            Assert.True(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: null,
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: interval));

            Assert.False(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: now - interval + TimeSpan.FromSeconds(1),
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: interval));

            Assert.True(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: now - interval,
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: interval));

            Assert.True(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: now - interval - TimeSpan.FromSeconds(1),
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: interval));

            Assert.False(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: now.AddMinutes(5),
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: interval));
        }

        [Fact]
        public void NoConfiguredModeIsNeverDueAndAFailedSourceRetries()
        {
            var now = new DateTimeOffset(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);
            var last = now.AddMinutes(-10);

            Assert.False(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: last,
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: null));

            Assert.False(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: null,
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: TimeSpan.Zero));

            // A failed source keeps its old timestamp, so the next tick past the boundary
            // asks for it again.
            var interval = TimeSpan.FromMinutes(15);

            Assert.False(EpgSchedulePolicy.IsDue(
                now,
                lastUpdatedAt: last,
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: interval));

            Assert.True(EpgSchedulePolicy.IsDue(
                now.AddMinutes(10),
                lastUpdatedAt: last,
                TimeZoneInfo.Utc,
                refreshTime: null,
                refreshInterval: interval));
        }

        private static bool IsDaily(
            DateTimeOffset nowUtc,
            DateTimeOffset? lastUpdatedAt,
            TimeZoneInfo timeZone,
            TimeOnly refreshTime)
            => EpgSchedulePolicy.IsDue(
                nowUtc,
                lastUpdatedAt,
                timeZone,
                refreshTime,
                refreshInterval: null);
    }
}
