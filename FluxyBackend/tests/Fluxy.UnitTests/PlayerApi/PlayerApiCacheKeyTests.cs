using Fluxy.Application.PlayerApi.Utils;
using Fluxy.Core.PlayerApi.Utils;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>
    /// Player API cache key canonicalization and fixed TTL constants.
    /// </summary>
    public sealed class PlayerApiCacheKeyTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";

        [Fact]
        public void KeyHasVersionedPrefixAndLowercaseSha256Suffix()
        {
            var key = PlayerApiCacheKey.Build("base_info", PlaylistId);

            Assert.StartsWith("fluxy:player:v1:", key, StringComparison.Ordinal);
            var suffix = key["fluxy:player:v1:".Length..];
            Assert.Equal(64, suffix.Length);
            Assert.Matches("^[0-9a-f]{64}$", suffix);
        }

        [Fact]
        public void KeyIsStableAndChangesWithEveryInput()
        {
            var baseline = PlayerApiCacheKey.Build("video_streams", PlaylistId, null, 1, 50);

            Assert.Equal(baseline, PlayerApiCacheKey.Build("video_streams", PlaylistId, null, 1, 50));
            Assert.NotEqual(baseline, PlayerApiCacheKey.Build("audio_streams", PlaylistId, null, 1, 50));
            Assert.NotEqual(baseline, PlayerApiCacheKey.Build("video_streams", "other", null, 1, 50));
            Assert.NotEqual(baseline, PlayerApiCacheKey.Build("video_streams", PlaylistId, null, 2, 50));
            Assert.NotEqual(baseline, PlayerApiCacheKey.Build("video_streams", PlaylistId, null, 1, 200));
            Assert.NotEqual(
                PlayerApiCacheKey.Build("vod_info", PlaylistId, "11111111-2222-3333-4444-555555555555"),
                PlayerApiCacheKey.Build("vod_info", PlaylistId, "aaaaaaaa-2222-3333-4444-555555555555"));
        }

        [Fact]
        public void ValidUuidPathIdIsNormalizedAcrossCases()
        {
            var upper = PlayerApiCacheKey.Build(
                "vod_info",
                PlaylistId,
                "AAAAAAAA-BBBB-CCCC-DDDD-EEEEEEEEEEEE");
            var lower = PlayerApiCacheKey.Build(
                "vod_info",
                PlaylistId,
                "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee");

            Assert.Equal(upper, lower);
        }

        [Fact]
        public void TtlConstantsMatchTheFrozenClasses()
        {
            Assert.Equal(60, PlayerApiCacheTtls.BaseInfoSeconds);
            Assert.Equal(60, PlayerApiCacheTtls.GuideSeconds);
            Assert.Equal(300, PlayerApiCacheTtls.ContentSeconds);
            Assert.Equal(TimeSpan.FromSeconds(60), PlayerApiCacheTtls.BaseInfo);
            Assert.Equal(TimeSpan.FromSeconds(60), PlayerApiCacheTtls.Guide);
            Assert.Equal(TimeSpan.FromSeconds(300), PlayerApiCacheTtls.Content);
        }
    }
}
