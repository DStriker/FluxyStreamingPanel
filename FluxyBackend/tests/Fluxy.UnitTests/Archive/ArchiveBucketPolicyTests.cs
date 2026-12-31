using Fluxy.Application.Archive.Utils;
using Fluxy.Core.Archive.Enums;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Streaming.Options;
using Fluxy.UnitTests.Settings;

namespace Fluxy.UnitTests.Archive
{
    /// <summary>
    /// EPG/hourly bucket resolution, DST repeated hours, UTC fallback, guide gaps and the cap.
    /// </summary>
    public sealed class ArchiveBucketPolicyTests
    {
        private static readonly DateTimeOffset Start = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task ExactProgrammeBecomesEpgBucketWithSnapshotMetadata()
        {
            var sourceId = Guid.NewGuid();
            var programme = Programme(sourceId, "channel-1", Start, Start.AddHours(1), "News");
            var policy = Policy([programme], "UTC");

            var bucket = await policy.ResolveAsync(sourceId, "channel-1", Start.AddMinutes(5), TestContext.Current.CancellationToken);

            Assert.Equal(ArchiveRecordingKind.EpgProgramme, bucket.Kind);
            Assert.Equal(programme.Id, bucket.ProgrammeEpgDataId);
            Assert.Equal("News", bucket.ProgrammeTitle);
            Assert.Equal(Start, bucket.ProgrammeStart);
            Assert.Equal(Start.AddHours(1), bucket.ProgrammeEnd);
            Assert.Equal("channel-1", bucket.EpgChannelKey);
        }

        [Fact]
        public async Task GuideGapOrUnconfiguredPairFallsBackToHourlyWithNullMetadata()
        {
            var policy = Policy([], "UTC");

            var gap = await policy.ResolveAsync(Guid.NewGuid(), "channel-1", Start.AddMinutes(5), TestContext.Current.CancellationToken);
            var unconfigured = await policy.ResolveAsync(null, null, Start.AddMinutes(5), TestContext.Current.CancellationToken);

            Assert.Equal(ArchiveRecordingKind.Hourly, gap.Kind);
            Assert.Null(gap.ProgrammeEpgDataId);
            Assert.Null(gap.ProgrammeTitle);
            Assert.Equal(ArchiveRecordingKind.Hourly, unconfigured.Kind);
            Assert.Equal("hour:2026-01-01-10@0", gap.Key);
        }

        [Fact]
        public async Task InvalidTimeZoneFallsBackToUtc()
        {
            var policy = Policy([], "Not/A/RealZone");

            var bucket = await policy.ResolveAsync(null, null, Start.AddMinutes(5), TestContext.Current.CancellationToken);

            Assert.Equal("hour:2026-01-01-10@0", bucket.Key);
        }

        [Fact]
        public async Task DstRepeatedHourProducesDistinctKeysByOffset()
        {
            string zoneId;

            if (TimeZoneInfo.TryFindSystemTimeZoneById("America/New_York", out _))
            {
                zoneId = "America/New_York";
            }
            else
            {
                zoneId = "Eastern Standard Time";
            }

            var policy = Policy([], zoneId);
            var first = new DateTimeOffset(2026, 11, 1, 1, 30, 0, TimeSpan.FromHours(-4));
            var second = new DateTimeOffset(2026, 11, 1, 1, 30, 0, TimeSpan.FromHours(-5));

            var firstBucket = await policy.ResolveAsync(null, null, first, TestContext.Current.CancellationToken);
            var secondBucket = await policy.ResolveAsync(null, null, second, TestContext.Current.CancellationToken);

            Assert.Equal(ArchiveRecordingKind.Hourly, firstBucket.Kind);
            Assert.NotEqual(firstBucket.Key, secondBucket.Key);
            Assert.Contains("-240", firstBucket.Key);
            Assert.Contains("-300", secondBucket.Key);
        }

        [Fact]
        public void CapReachedWhenChunkStartsAtOrBeyondConfiguredMinutes()
        {
            var policy = Policy([], "UTC", maxMinutes: 360);

            Assert.False(policy.IsCapReached(Start, Start.AddMinutes(359)));
            Assert.True(policy.IsCapReached(Start, Start.AddMinutes(360)));
            Assert.True(policy.IsCapReached(Start, Start.AddMinutes(361)));
        }

        private static ArchiveBucketPolicy Policy(
            IReadOnlyList<EpgData> programmes,
            string timeZone,
            int maxMinutes = 360)
        {
            var snapshot = FakeSettingsSnapshotProvider.DefaultApplication() with
            {
                DefaultTimeZone = timeZone
            };
            var settings = new FakeSettingsSnapshotProvider(snapshot);

            return new ArchiveBucketPolicy(
                new FakeEpgData(programmes),
                settings,
                new StreamingOptions { ArchiveMaxRecordingMinutes = maxMinutes });
        }

        private static EpgData Programme(Guid sourceId, string channelId, DateTimeOffset start, DateTimeOffset end, string title) => new()
        {
            Id = Guid.NewGuid(),
            SourceId = sourceId,
            ChannelId = channelId,
            Title = title,
            StartDate = start,
            EndDate = end
        };

        private sealed class FakeEpgData : IEpgDataRepository
        {
            private readonly IReadOnlyList<EpgData> _programmes;

            public FakeEpgData(IReadOnlyList<EpgData> programmes) => _programmes = programmes;

            public Task<EpgData?> FindProgrammeAtAsync(
                Guid sourceId,
                string channelKey,
                DateTimeOffset instant,
                CancellationToken cancellationToken = default)
                => Task.FromResult(_programmes.FirstOrDefault(programme =>
                    programme.SourceId == sourceId
                    && programme.ChannelId == channelKey
                    && programme.StartDate <= instant
                    && programme.EndDate > instant));

            public Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task ReplaceForSourceAsync(Guid sourceId, IReadOnlyList<EpgData> programmes, DateTimeOffset refreshedAt, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> PruneAsync(Guid sourceId, DateTimeOffset cutoff, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> PruneUnusedAsync(Guid sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> ClearRawDataAsync(Guid sourceId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<EpgData>> ListProgrammesAsync(IReadOnlyCollection<EpgGuideMapping> mappings, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<EpgPlaylistAccessRow?> GetPlaylistAccessAsync(string playlistId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }
}
