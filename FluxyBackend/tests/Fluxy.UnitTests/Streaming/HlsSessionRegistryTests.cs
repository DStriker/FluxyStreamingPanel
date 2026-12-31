using Fluxy.Application.Streaming.Services;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class HlsSessionRegistryTests
    {
        private static readonly DateTimeOffset Now = new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public void SessionValidatesOwnerAndStreamAndTouchesActivity()
        {
            var time = new FakeTimeProvider(Now);
            var registry = new HlsSessionRegistry(time);
            var connection = Guid.NewGuid();
            var subscription = Guid.NewGuid();
            var stream = Guid.NewGuid();
            registry.Register(connection, subscription, stream, "play_token=a", CancellationToken.None);

            Assert.False(registry.TryValidateAndTouch(connection, Guid.NewGuid(), stream, out _));
            Assert.False(registry.TryValidateAndTouch(connection, subscription, Guid.NewGuid(), out _));
            Assert.False(registry.TryValidateAndTouch(Guid.NewGuid(), subscription, stream, out _));
            Assert.True(registry.TryValidateAndTouch(connection, subscription, stream, out var query));
            Assert.Equal("play_token=a", query);

            time.Advance(TimeSpan.FromSeconds(20));
            Assert.True(registry.TryValidateAndTouch(connection, subscription, stream, out _));
            time.Advance(TimeSpan.FromSeconds(20));
            Assert.Empty(registry.TakeExpired(time.GetUtcNow(), TimeSpan.FromSeconds(30)));
            Assert.Single(registry.TakeExpired(time.GetUtcNow(), TimeSpan.FromSeconds(15)));
            Assert.False(registry.TryValidateAndTouch(connection, subscription, stream, out _));
        }

        [Fact]
        public void CancelledRegistryTokenRefusesSessionAndSweeperTakesIt()
        {
            var time = new FakeTimeProvider(Now);
            var registry = new HlsSessionRegistry(time);
            var cts = new CancellationTokenSource();
            var connection = Guid.NewGuid();
            registry.Register(connection, Guid.NewGuid(), Guid.NewGuid(), null, cts.Token);

            cts.Cancel();

            Assert.False(registry.TryValidateAndTouch(connection, Guid.NewGuid(), Guid.NewGuid(), out _));
            var expired = registry.TakeExpired(Now, TimeSpan.FromMinutes(5));
            Assert.Equal([connection], expired);
        }

        [Fact]
        public void RemoveByConnectionStreamAndSubscription()
        {
            var registry = new HlsSessionRegistry(new FakeTimeProvider(Now));
            var subscription = Guid.NewGuid();
            var stream = Guid.NewGuid();
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var other = Guid.NewGuid();
            var otherSubscription = Guid.NewGuid();
            registry.Register(first, subscription, stream, null, CancellationToken.None);
            registry.Register(second, subscription, stream, null, CancellationToken.None);
            registry.Register(other, otherSubscription, Guid.NewGuid(), null, CancellationToken.None);

            registry.Remove(first);
            Assert.Single(registry.RemoveForStream(stream));
            Assert.Equal(1, registry.RemoveForSubscription(otherSubscription));
            Assert.Empty(registry.TakeExpired(Now.AddHours(1), TimeSpan.Zero));
        }
    }
}
