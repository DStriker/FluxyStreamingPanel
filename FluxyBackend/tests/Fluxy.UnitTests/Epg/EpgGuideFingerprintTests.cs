using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Rows;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The guide cache fingerprint: a 64-character lower-case SHA-256 hex whose canonical
    /// input is order-insensitive and sensitive to every selected mapping, name, logo, source
    /// refresh moment and the panel service name.
    /// </summary>
    public sealed class EpgGuideFingerprintTests
    {
        private const string DefaultServiceName = "Fluxy Streaming panel";
        private static readonly Guid SourceA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        private static readonly Guid SourceB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        private static readonly DateTimeOffset Updated =
            new(2026, 12, 25, 4, 0, 0, TimeSpan.Zero);

        [Fact]
        public void TheFingerprintIsSixtyFourLowercaseHexCharacters()
        {
            var fingerprint = EpgGuideFingerprint.Compute(
                [Row(SourceA, "ch-one", "Alpha", "https://logo/a.png")],
                DefaultServiceName);

            Assert.Matches("^[0-9a-f]{64}$", fingerprint);
            Assert.Equal(64, fingerprint.Length);
        }

        [Fact]
        public void ServiceNameChangesTheFingerprintIncludingEmptySelectionAndIsAlwaysIncluded()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "ch-one", "Alpha", "https://logo/a.png")
            };

            Assert.NotEqual(
                EpgGuideFingerprint.Compute(rows, "Service A"),
                EpgGuideFingerprint.Compute(rows, "Service B"));

            Assert.NotEqual(
                EpgGuideFingerprint.Compute([], "Service A"),
                EpgGuideFingerprint.Compute([], "Service B"));

            Assert.NotEqual(
                EpgGuideFingerprint.Compute([], null),
                EpgGuideFingerprint.Compute([], DefaultServiceName));

            Assert.NotEqual(
                EpgGuideFingerprint.Compute([], string.Empty),
                EpgGuideFingerprint.Compute([], DefaultServiceName));
        }

        [Fact]
        public void InputRowOrderDoesNotMatter()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "ch-one", "Alpha", "https://logo/a.png"),
                Row(SourceA, "ch-one", "Beta", null),
                Row(SourceB, "ch-two", "Gamma", "https://logo/b.png"),
                Row(SourceB, "ch-one", "Delta", "https://logo/delta.png"),
                Row(SourceA, "ch-three", "Epsilon", "https://logo/e.png")
            };

            var first = EpgGuideFingerprint.Compute(rows, DefaultServiceName);

            rows.Reverse();

            var second = EpgGuideFingerprint.Compute(rows, DefaultServiceName);
            var third = EpgGuideFingerprint.Compute(
                rows
                    .OrderBy(row => row.StreamName, StringComparer.Ordinal)
                    .ToList(),
                DefaultServiceName);

            Assert.Equal(first, second);
            Assert.Equal(first, third);
        }

        [Fact]
        public void EverySelectedInputChangesTheFingerprint()
        {
            var baseRows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "ch-one", "Alpha", "https://logo/a.png", Updated),
                Row(SourceA, "ch-one", "Beta", null, Updated),
                Row(SourceB, "ch-two", "Gamma", "https://logo/b.png", null)
            };

            var baseline = EpgGuideFingerprint.Compute(baseRows, DefaultServiceName);

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows
                .Select(row => row with { ChannelKey = "ch-other" })
                .ToList(), DefaultServiceName));

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows
                .Select(row => row with { SourceId = Guid.NewGuid() })
                .ToList(), DefaultServiceName));

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows
                .Select((row, index) => index == 0 ? row with { StreamName = "Changed" } : row)
                .ToList(), DefaultServiceName));

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows
                .Select((row, index) => index == 0 ? row with { LogoUrl = "https://logo/changed.png" } : row)
                .ToList(), DefaultServiceName));

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows
                .Select((row, index) => index == 2 ? row with { LogoUrl = null } : row)
                .ToList(), DefaultServiceName));

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows
                .Select((row, index) => index < 2 ? row with { SourceLastEpgUpdatedAt = Updated.AddSeconds(1) } : row)
                .ToList(), DefaultServiceName));

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows
                .Select((row, index) => index < 2 ? row with { SourceLastEpgUpdatedAt = null } : row)
                .ToList(), DefaultServiceName));

            Assert.NotEqual(baseline, EpgGuideFingerprint.Compute(baseRows, "Renamed panel"));
        }

        [Fact]
        public void TheSameInstantInDifferentOffsetsProducesTheSameFingerprint()
        {
            var utcRow = Row(SourceA, "ch", "Alpha", null, new DateTimeOffset(2026, 12, 25, 4, 0, 0, TimeSpan.Zero));
            var offsetRow = utcRow with
            {
                SourceLastEpgUpdatedAt = new DateTimeOffset(2026, 12, 25, 6, 0, 0, TimeSpan.FromHours(2))
            };

            Assert.Equal(
                EpgGuideFingerprint.Compute([utcRow], DefaultServiceName),
                EpgGuideFingerprint.Compute([offsetRow], DefaultServiceName));
        }

        [Fact]
        public void AnEmptySelectionStillProducesAStableFingerprint()
        {
            var first = EpgGuideFingerprint.Compute([], DefaultServiceName);
            var second = EpgGuideFingerprint.Compute([], DefaultServiceName);

            Assert.Matches("^[0-9a-f]{64}$", first);
            Assert.Equal(first, second);
        }

        private static EpgGuideChannelRow Row(
            Guid sourceId,
            string channelKey,
            string streamName,
            string? logoUrl,
            DateTimeOffset? lastUpdated = null)
            => new()
            {
                SourceId = sourceId,
                ChannelKey = channelKey,
                StreamName = streamName,
                LogoUrl = logoUrl,
                SourceLastEpgUpdatedAt = lastUpdated
            };
    }
}
