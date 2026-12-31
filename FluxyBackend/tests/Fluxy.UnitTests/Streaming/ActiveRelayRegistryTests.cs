using Fluxy.Application.Streaming.Services;

namespace Fluxy.UnitTests.Streaming
{
    /// <summary>
    /// Process-wide relay registry: register, unregister, reset cancellation and linked tokens.
    /// </summary>
    public sealed class ActiveRelayRegistryTests
    {
        [Fact]
        public void RegisterUnregisterAndCancelAllForSubscription()
        {
            var registry = new ActiveRelayRegistry();
            var subscriptionA = Guid.NewGuid();
            var subscriptionB = Guid.NewGuid();
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            var other = Guid.NewGuid();

            Assert.True(registry.TryRegister(first, subscriptionA, Guid.NewGuid(), Fluxy.Core.Subscriptions.Enums.ConnectionStreamKind.VideoStream, out var firstToken));
            Assert.True(registry.TryRegister(second, subscriptionA, Guid.NewGuid(), Fluxy.Core.Subscriptions.Enums.ConnectionStreamKind.VideoStream, out var secondToken));
            Assert.True(registry.TryRegister(other, subscriptionB, Guid.NewGuid(), Fluxy.Core.Subscriptions.Enums.ConnectionStreamKind.VideoStream, out var otherToken));
            Assert.False(firstToken.IsCancellationRequested);

            Assert.Equal(2, registry.CancelAllForSubscription(subscriptionA));
            Assert.True(firstToken.IsCancellationRequested);
            Assert.True(secondToken.IsCancellationRequested);
            Assert.False(otherToken.IsCancellationRequested);

            // A second reset finds entries already cancelled and counts none, while keeping the
            // cancelled entry findable by LinkedToken until the session unregisters it.
            Assert.Equal(0, registry.CancelAllForSubscription(subscriptionA));
            Assert.True(registry.LinkedToken(first, CancellationToken.None).IsCancellationRequested);

            Assert.Equal(1, registry.CancelAllForSubscription(subscriptionB));
            registry.Unregister(other);
            Assert.True(registry.LinkedToken(other, CancellationToken.None).IsCancellationRequested);
        }

        [Fact]
        public void RequestAbortCancelsTheRegisteredToken()
        {
            var registry = new ActiveRelayRegistry();
            var connection = Guid.NewGuid();
            Assert.True(registry.TryRegister(connection, Guid.NewGuid(), Guid.NewGuid(), Fluxy.Core.Subscriptions.Enums.ConnectionStreamKind.VideoStream, out _));

            using var request = new CancellationTokenSource();
            var linked = registry.LinkedToken(connection, request.Token);
            Assert.False(linked.IsCancellationRequested);

            request.Cancel();
            Assert.True(linked.IsCancellationRequested);
        }

        [Fact]
        public void UnknownConnectionFailsClosed()
        {
            var registry = new ActiveRelayRegistry();
            Assert.True(registry.LinkedToken(Guid.NewGuid(), CancellationToken.None).IsCancellationRequested);
            Assert.Equal(0, registry.CancelAllForSubscription(Guid.NewGuid()));
            registry.Unregister(Guid.NewGuid());
        }

        [Fact]
        public void CancelForStreamCancelsAndRemovesEntriesSoTheIdCanBeRegisteredAgain()
        {
            var registry = new ActiveRelayRegistry();
            var connection = Guid.NewGuid();
            var subscription = Guid.NewGuid();
            var stream = Guid.NewGuid();
            Assert.True(registry.TryRegister(connection, subscription, stream, Fluxy.Core.Subscriptions.Enums.ConnectionStreamKind.VideoStream, out var token));

            Assert.Equal(1, registry.CancelForStream(stream));
            Assert.True(token.IsCancellationRequested);
            Assert.True(registry.TryRegister(connection, subscription, stream, Fluxy.Core.Subscriptions.Enums.ConnectionStreamKind.VideoStream, out _));
            registry.Unregister(connection);
        }
    }
}
