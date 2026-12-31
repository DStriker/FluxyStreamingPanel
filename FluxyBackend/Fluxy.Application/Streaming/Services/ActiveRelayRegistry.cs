using System.Collections.Concurrent;
using Fluxy.Core.Streaming.Interfaces;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Process-wide registry of live in-process relay sessions, keyed by connection row id.
    /// </summary>
    /// <remarks>
    /// An entry stays in the dictionary after its token is cancelled until the relay session
    /// unregisters it. Keeping it there is what lets a reset that completes before the session
    /// asks for its linked token still be observed as cancellation: the session finds the
    /// already-cancelled entry rather than falling back to the request token.
    /// </remarks>
    public sealed class ActiveRelayRegistry : IActiveRelayRegistry
    {
        private readonly ConcurrentDictionary<Guid, Entry> _entries = new();

        /// <inheritdoc />
        public bool TryRegister(
            Guid connectionId,
            Guid subscriptionId,
            Guid streamId,
            out CancellationToken cancellationToken)
        {
            var entry = new Entry(subscriptionId, streamId);

            if (!_entries.TryAdd(connectionId, entry))
            {
                entry.Dispose();
                cancellationToken = default;
                return false;
            }

            cancellationToken = entry.Token;
            return true;
        }

        /// <inheritdoc />
        public void Unregister(Guid connectionId)
        {
            if (_entries.TryRemove(connectionId, out var entry))
            {
                entry.Dispose();
            }
        }

        /// <inheritdoc />
        public int CancelAllForSubscription(Guid subscriptionId)
        {
            var cancelled = 0;

            foreach (var pair in _entries)
            {
                if (pair.Value.SubscriptionId != subscriptionId)
                {
                    continue;
                }

                if (pair.Value.Cancel())
                {
                    cancelled++;
                }
            }

            return cancelled;
        }

        /// <inheritdoc />
        public int CancelForStream(Guid streamId)
        {
            var cancelled = 0;

            foreach (var pair in _entries)
            {
                if (pair.Value.StreamId != streamId)
                {
                    continue;
                }

                var entry = pair.Value;

                if (!_entries.TryRemove(pair.Key, out var removedEntry))
                {
                    continue;
                }

                if (removedEntry.Cancel())
                {
                    cancelled++;
                }

                removedEntry.Dispose();
            }

            return cancelled;
        }

        /// <inheritdoc />
        public CancellationToken LinkedToken(Guid connectionId, CancellationToken requestAborted)
        {
            if (!_entries.TryGetValue(connectionId, out var entry))
            {
                // No registration means the connection never opened or was already released; fail
                // closed so a missing entry cannot accidentally stream past a reset.
                return new CancellationToken(canceled: true);
            }

            if (requestAborted.CanBeCanceled)
            {
                _ = requestAborted.Register(
                    static state => ((Entry)state!).Cancel(),
                    entry);
            }

            return entry.Token;
        }

        private sealed class Entry : IDisposable
        {
            private readonly CancellationTokenSource _source = new();
            private int _cancelled;

            public Entry(Guid subscriptionId, Guid streamId)
            {
                SubscriptionId = subscriptionId;
                StreamId = streamId;
                Token = _source.Token;
            }

            public Guid SubscriptionId { get; }

            public Guid StreamId { get; }

            public CancellationToken Token { get; }

            public bool Cancel()
            {
                if (Interlocked.Exchange(ref _cancelled, 1) != 1)
                {
                    try
                    {
                        _source.Cancel();
                    }
                    catch (ObjectDisposedException)
                    {
                        // The session unregistered concurrently; cancellation is already moot.
                    }

                    return true;
                }

                return false;
            }

            public void Dispose()
            {
                try
                {
                    _source.Dispose();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        }
    }
}
