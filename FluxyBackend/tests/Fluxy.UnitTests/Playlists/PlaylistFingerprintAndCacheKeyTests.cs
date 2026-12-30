using Fluxy.Application.Playlists.Utils;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Utils;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>
    /// The playlist document fingerprint and cache key: deterministic length-prefixed SHA-256,
    /// every output-affecting field changes the fingerprint, every key segment changes the key,
    /// and null differs from empty.
    /// </summary>
    public sealed class PlaylistFingerprintAndCacheKeyTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";
        private const string BaseUrl = "https://media.example:8443";

        [Fact]
        public void FingerprintIsStableLowerHexAndEmptyDocumentIsStableToo()
        {
            var document = Document();

            var first = PlaylistFingerprint.Compute(document);
            var second = PlaylistFingerprint.Compute(document);

            Assert.Equal(first, second);
            Assert.Equal(64, first.Length);
            Assert.Equal(first.ToLowerInvariant(), first);
            Assert.All(first, character => Assert.True(char.IsAsciiHexDigitLower(character)));

            var empty = Document(entries: []);
            var emptyFirst = PlaylistFingerprint.Compute(empty);
            Assert.Equal(emptyFirst, PlaylistFingerprint.Compute(empty));
            Assert.NotEqual(first, emptyFirst);
        }

        [Fact]
        public void EveryOutputAffectingFieldChangesTheFingerprint()
        {
            var baseline = Document();
            var baselineFingerprint = PlaylistFingerprint.Compute(baseline);

            var variants = new[]
            {
                baseline with { PlaylistId = "fedcba9876543210fedcba9876543210" },
                baseline with { Slug = "m3u_short" },
                baseline with { RequestedStreamType = PlaylistStreamType.Ts },
                baseline with { Enigma2BouquetName = "Other bouquet" },
                baseline with { Entries = [baseline.Entries[0] with { Kind = PlaylistEntryKind.AudioStream }] },
                baseline with { Entries = [baseline.Entries[0] with { ContentId = Guid.NewGuid() }] },
                baseline with { Entries = [baseline.Entries[0] with { Name = "Renamed" }] },
                baseline with { Entries = [baseline.Entries[0] with { Category = "Other" }] },
                baseline with { Entries = [baseline.Entries[0] with { LogoUrl = "https://logo.test/new.png" }] },
                baseline with { Entries = [baseline.Entries[0] with { EpgChannelId = "epg-other" }] },
                baseline with { Entries = [baseline.Entries[0] with { Enigma2Sid = ":0:19:other:" }] },
                baseline with { Entries = [baseline.Entries[0] with { StreamType = PlaylistStreamType.Ts }] },
                baseline with { Entries = [baseline.Entries[0] with { RelativeLinkPath = "/live/other" }] },
                baseline with { Entries = [baseline.Entries[0] with { SeasonNumber = 2 }] },
                baseline with { Entries = [baseline.Entries[0] with { EpisodeNumber = 9 }] },
                baseline with
                {
                    Entries =
                    [
                        baseline.Entries[1],
                        baseline.Entries[0]
                    ]
                }
            };

            foreach (var variant in variants)
            {
                Assert.NotEqual(baselineFingerprint, PlaylistFingerprint.Compute(variant));
            }

            // Null differs from empty: an absent logo is its own value.
            var withNullLogo = Document(entries: [Entry(logoUrl: null)]);
            var withEmptyLogo = Document(entries: [Entry(logoUrl: "")]);
            Assert.NotEqual(
                PlaylistFingerprint.Compute(withNullLogo),
                PlaylistFingerprint.Compute(withEmptyLogo));
        }

        [Fact]
        public void CacheKeyIsStableVersionedAndChangesWithEverySegment()
        {
            var fingerprint = PlaylistFingerprint.Compute(Document());

            var key = PlaylistCacheKey.Build(BaseUrl, PlaylistId, "m3u", PlaylistStreamType.Ts, fingerprint);

            Assert.StartsWith("fluxy:playlist:v1:", key, StringComparison.Ordinal);
            Assert.Equal(key, PlaylistCacheKey.Build(BaseUrl, PlaylistId, "m3u", PlaylistStreamType.Ts, fingerprint));
            var hex = key["fluxy:playlist:v1:".Length..];
            Assert.Equal(64, hex.Length);
            Assert.Equal(hex.ToLowerInvariant(), hex);

            var variants = new[]
            {
                PlaylistCacheKey.Build("http://media.example:8443", PlaylistId, "m3u", PlaylistStreamType.Ts, fingerprint),
                PlaylistCacheKey.Build("https://other.example:8443", PlaylistId, "m3u", PlaylistStreamType.Ts, fingerprint),
                PlaylistCacheKey.Build(BaseUrl, "fedcba9876543210fedcba9876543210", "m3u", PlaylistStreamType.Ts, fingerprint),
                PlaylistCacheKey.Build(BaseUrl, PlaylistId, "m3u_short", PlaylistStreamType.Ts, fingerprint),
                PlaylistCacheKey.Build(BaseUrl, PlaylistId, "m3u", PlaylistStreamType.Hls, fingerprint),
                PlaylistCacheKey.Build(BaseUrl, PlaylistId, "m3u", PlaylistStreamType.Ts, new string('0', 64))
            };

            Assert.All(variants, variant => Assert.NotEqual(key, variant));
        }

        private static PlaylistDocument Document(IReadOnlyList<PlaylistEntry>? entries = null) => new()
        {
            PlaylistId = PlaylistId,
            Slug = "m3u",
            RequestedStreamType = PlaylistStreamType.Hls,
            Enigma2BouquetName = "Fluxy IPTV",
            Entries = entries ?? [Entry(), Entry2()]
        };

        private static PlaylistEntry Entry(string? logoUrl = "https://logo.test/a.png") => new()
        {
            Kind = PlaylistEntryKind.VideoStream,
            ContentId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Name = "Channel One",
            Category = "News",
            LogoUrl = logoUrl,
            EpgChannelId = "epg-abc",
            Enigma2Sid = ":0:19:1234:0:0:0:0:0:0:",
            StreamType = PlaylistStreamType.Hls,
            RelativeLinkPath = $"/live/{PlaylistId}/11111111-1111-1111-1111-111111111111/hls",
            SeasonNumber = 1,
            EpisodeNumber = 2
        };

        private static PlaylistEntry Entry2() => new()
        {
            Kind = PlaylistEntryKind.Vod,
            ContentId = Guid.Parse("22222222-2222-2222-2222-222222222222"),
            Name = "Film One",
            Category = "Movies",
            RelativeLinkPath = $"/vod/{PlaylistId}/22222222-2222-2222-2222-222222222222"
        };
    }
}
