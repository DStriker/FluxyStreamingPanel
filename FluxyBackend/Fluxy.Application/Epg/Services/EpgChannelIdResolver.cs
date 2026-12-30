using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.Application.Epg.Services
{
    /// <summary>
    /// Process-scoped bounded memo around <see cref="EpgChannelId.For"/>.
    /// </summary>
    /// <remarks>
    /// The id of a <c>(sourceId, channelKey)</c> pair is deterministic and immutable, so there is
    /// no invalidation. Eviction is memory hygiene only: a later recomputation of the same pair
    /// returns the same id. The least-recently-used pair is evicted when
    /// <see cref="DefaultCapacity"/> distinct pairs are held.
    /// </remarks>
    public sealed class EpgChannelIdResolver : IEpgChannelIdResolver
    {
        /// <summary>Default maximum number of pairs memoized in one process.</summary>
        public const int DefaultCapacity = 10_000;

        private readonly int _capacity;
        private readonly object _gate = new();
        private readonly Dictionary<(Guid SourceId, string ChannelKey), LinkedListNode<MemoEntry>> _nodes = [];
        private readonly LinkedList<MemoEntry> _usage = [];

        /// <summary>
        /// Initializes a new instance of the <see cref="EpgChannelIdResolver"/> class.
        /// </summary>
        public EpgChannelIdResolver()
            : this(DefaultCapacity)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="EpgChannelIdResolver"/> class with a
        /// specific capacity, used by tests to exercise eviction.
        /// </summary>
        /// <param name="capacity">Maximum distinct pairs held; at least one.</param>
        public EpgChannelIdResolver(int capacity)
        {
            if (capacity < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), capacity, "Capacity must be at least one.");
            }

            _capacity = capacity;
        }

        /// <summary>Number of distinct pairs currently memoized; memory-hygiene diagnostics.</summary>
        public int CachedCount
        {
            get
            {
                lock (_gate)
                {
                    return _nodes.Count;
                }
            }
        }

        /// <inheritdoc />
        public string Resolve(Guid sourceId, string channelKey)
        {
            ArgumentNullException.ThrowIfNull(channelKey);

            var key = (sourceId, channelKey);

            lock (_gate)
            {
                if (_nodes.TryGetValue(key, out var existing))
                {
                    _usage.Remove(existing);
                    _usage.AddLast(existing);

                    return existing.Value.ChannelId;
                }

                var channelId = EpgChannelId.For(sourceId, channelKey);
                var node = _usage.AddLast(new MemoEntry(sourceId, channelKey, channelId));
                _nodes[key] = node;

                while (_usage.Count > _capacity)
                {
                    var oldest = _usage.First!;
                    _usage.RemoveFirst();
                    _nodes.Remove((oldest.Value.SourceId, oldest.Value.ChannelKey));
                }

                return channelId;
            }
        }

        private sealed record MemoEntry(Guid SourceId, string ChannelKey, string ChannelId);
    }
}
