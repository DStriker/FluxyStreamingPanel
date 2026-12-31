using System.Collections.Concurrent;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Subscriptions.Enums;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Process-wide registry of live in-process relay sessions, keyed by connection row id.
    /// </summary>
    /// <remarks>
    /// An entry stays in the dictionary after its token is cancelled until the relay session
    /// unregisters it. Keeping it there is what lets a reset that completes before the session
    /// asks for its linked token still be observed as cancellation: the session finds the
    /// already-cancelled entry rather than falling back to the request token. Every entry also
    /// carries its connection stream kind so a stream lifecycle can cancel only live generated
    /// viewers while keeping timeshift viewers of completed archive files.
    /// </remarks>
    public sealed class ActiveRelayRegistry : IActiveRelayRegistry
    {
        private readonly ConcurrentDictionary<Guid, Entry> _entries = new();

        /// <inheritdoc />
        public bool TryRegister(
            Guid connectionId,
            Guid subscriptionId,
            Guid streamId,
            ConnectionStreamKind streamKind,
            out CancellationToken cancellationToken)
        {
            var entry = new Entry(subscriptionId, streamId, streamKind);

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
            => CancelMatching(entry => entry.StreamId == streamId);

        /// <inheritdoc />
        public int CancelForStream(Guid streamId, ConnectionStreamKind streamKind)
            => CancelMatching(entry => entry.StreamId == streamId && entry.StreamKind == streamKind);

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

        private int CancelMatching(Func<Entry, bool> predicate)
        {
            var cancelled = 0;

            foreach (var pair in _entries)
            {
                if (!predicate(pair.Value))
                {
                    continue;
                }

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

        private sealed class Entry : IDisposable
        {
            private readonly CancellationTokenSource _source = new();
            private int _cancelled;

            public Entry(Guid subscriptionId, Guid streamId, ConnectionStreamKind streamKind)
            {
                SubscriptionId = subscriptionId;
                StreamId = streamId;
                StreamKind = streamKind;
                Token = _source.Token;
            }

            public Guid SubscriptionId { get; }

            public Guid StreamId { get; }

            public ConnectionStreamKind StreamKind { get; }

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
