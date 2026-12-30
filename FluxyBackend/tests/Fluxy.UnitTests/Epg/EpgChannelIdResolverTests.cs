using Fluxy.Application.Epg.Services;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The process-scoped bounded channel-id memo: equal deterministic ids, cache hits without
    /// growth, eviction at capacity and null-key rejection.
    /// </summary>
    public sealed class EpgChannelIdResolverTests
    {
        private static readonly Guid Source = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");

        [Fact]
        public void ResolveMatchesTheCanonicalHashAndMemoizesHits()
        {
            var resolver = new EpgChannelIdResolver(capacity: 4);

            var first = resolver.Resolve(Source, "channel-key");
            var second = resolver.Resolve(Source, "channel-key");

            Assert.Equal(EpgChannelId.For(Source, "channel-key"), first);
            Assert.Equal(first, second);
            Assert.Equal(1, resolver.CachedCount);
        }

        [Fact]
        public void DistinctPairsGrowTheMemoUpToCapacityAndEvictionKeepsItBounded()
        {
            var resolver = new EpgChannelIdResolver(capacity: 2);

            var a = resolver.Resolve(Source, "a");
            var b = resolver.Resolve(Source, "b");
            Assert.Equal(2, resolver.CachedCount);

            // A hit does not grow the memo.
            Assert.Equal(a, resolver.Resolve(Source, "a"));
            Assert.Equal(2, resolver.CachedCount);

            var c = resolver.Resolve(Source, "c");
            Assert.Equal(2, resolver.CachedCount);
            Assert.Equal(EpgChannelId.For(Source, "c"), c);

            // The evicted pair recomputes to the same immutable id.
            Assert.Equal(b, resolver.Resolve(Source, "b"));
            Assert.Equal(2, resolver.CachedCount);
        }

        [Fact]
        public void SameKeyUnderDifferentSourcesHasDifferentIds()
        {
            var resolver = new EpgChannelIdResolver();
            var otherSource = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

            Assert.NotEqual(
                resolver.Resolve(Source, "same"),
                resolver.Resolve(otherSource, "same"));
            Assert.Equal(2, resolver.CachedCount);
        }

        [Fact]
        public void NullChannelKeyIsRejected()
        {
            var resolver = new EpgChannelIdResolver();

            Assert.Throws<ArgumentNullException>(() => resolver.Resolve(Source, null!));
        }

        [Fact]
        public void CapacityMustBePositive()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new EpgChannelIdResolver(0));
        }
    }
}
