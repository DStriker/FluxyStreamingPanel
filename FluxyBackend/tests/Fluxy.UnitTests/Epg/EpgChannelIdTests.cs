using Fluxy.Core.Epg.Utils;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The frozen XMLTV channel-id contract: source UUID plus raw stored channel key hashed to
    /// a fixed 36-character <c>epg-</c> id, stable for one exact pair and distinct across
    /// sources, keys and XML-invalid or Unicode key spellings.
    /// </summary>
    public sealed class EpgChannelIdTests
    {
        private static readonly Guid SourceA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        private static readonly Guid SourceB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

        [Fact]
        public void KnownVectorsMatchTheFrozenAlgorithm()
        {
            Assert.Equal(
                "epg-1bac36cb6ee0212939a7c6cca8d93bdc",
                EpgChannelId.For(SourceA, "shared"));
            Assert.Equal(
                "epg-e06e2a8bd18f114eb2a48bf547b6a31a",
                EpgChannelId.For(SourceB, "shared"));
        }

        [Fact]
        public void IdsAreFixedLengthLowercaseHexWithTheEpgPrefix()
        {
            var id = EpgChannelId.For(SourceA, "ch-one");

            Assert.Matches("^epg-[0-9a-f]{32}$", id);
            Assert.Equal(36, id.Length);
        }

        [Fact]
        public void SamePairIsDeterministicAndDifferentSourceOrKeyChangesTheId()
        {
            var baseline = EpgChannelId.For(SourceA, "shared");

            Assert.Equal(baseline, EpgChannelId.For(SourceA, "shared"));
            Assert.NotEqual(baseline, EpgChannelId.For(SourceB, "shared"));
            Assert.NotEqual(baseline, EpgChannelId.For(SourceA, "Shared"));
            Assert.NotEqual(baseline, EpgChannelId.For(SourceA, "shared "));
            Assert.NotEqual(baseline, EpgChannelId.For(SourceA, "other"));

            var empty = EpgChannelId.For(SourceA, string.Empty);
            Assert.Matches("^epg-[0-9a-f]{32}$", empty);
            Assert.Equal(empty, EpgChannelId.For(SourceA, string.Empty));
            Assert.NotEqual(empty, EpgChannelId.For(SourceB, string.Empty));
        }

        [Fact]
        public void ColonsUnicodeXmlInvalidCharactersAndLongKeysProduceValidDistinctIds()
        {
            var keys = new[]
            {
                "a:b",
                "a",
                "Кириллица",
                "bad\u0001key",
                "bad\u0002key",
                "badkey",
                " ",
                new string('x', 200),
                new string('y', 200),
                string.Empty
            };

            var ids = keys.Select(key => EpgChannelId.For(SourceA, key)).ToList();

            Assert.All(ids, id =>
            {
                Assert.Matches("^epg-[0-9a-f]{32}$", id);
                Assert.Equal(36, id.Length);
            });
            Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
            Assert.NotEqual(
                EpgChannelId.For(SourceA, "bad\u0001key"),
                EpgChannelId.For(SourceA, "badkey"));
            Assert.NotEqual(
                EpgChannelId.For(SourceA, "bad\u0001key"),
                EpgChannelId.For(SourceA, "bad\u0002key"));
        }

        [Fact]
        public void NullChannelKeyThrowsArgumentNullException()
        {
            var exception = Assert.Throws<ArgumentNullException>(
                () => EpgChannelId.For(SourceA, null!));

            Assert.Equal("channelKey", exception.ParamName);
        }
    }
}
