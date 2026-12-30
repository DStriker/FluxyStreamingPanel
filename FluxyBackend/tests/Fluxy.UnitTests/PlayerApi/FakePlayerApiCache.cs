using Fluxy.Core.PlayerApi.Interfaces;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>Recording in-memory Player API cache: null results are never stored.</summary>
    internal sealed class FakePlayerApiCache : IPlayerApiCache
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public List<(string Key, TimeSpan Ttl)> Requests { get; } = [];

        public int Builds { get; private set; }

        public bool Contains(string key) => _values.ContainsKey(key);

        public async Task<string?> GetOrAddAsync(
            string key,
            TimeSpan ttl,
            Func<CancellationToken, Task<string?>> build,
            CancellationToken cancellationToken = default)
        {
            Requests.Add((key, ttl));

            if (_values.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var value = await build(cancellationToken);
            Builds++;

            if (value is not null)
            {
                _values[key] = value;
            }

            return value;
        }
    }
}
