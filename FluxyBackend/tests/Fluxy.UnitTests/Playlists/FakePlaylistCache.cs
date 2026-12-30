using Fluxy.Core.Playlists.Interfaces;

namespace Fluxy.UnitTests.Playlists
{
    /// <summary>Recording in-memory playlist cache: every rendered body is stored.</summary>
    internal sealed class FakePlaylistCache : IPlaylistCache
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public List<(string Key, TimeSpan Ttl)> Requests { get; } = [];

        public int Builds { get; private set; }

        public string? Cached(string key) => _values.GetValueOrDefault(key);

        public void Seed(string key, string body) => _values[key] = body;

        public Task<string> GetOrAddAsync(
            string key,
            TimeSpan ttl,
            Func<CancellationToken, Task<string>> build,
            CancellationToken cancellationToken = default)
        {
            Requests.Add((key, ttl));

            if (_values.TryGetValue(key, out var cached))
            {
                return Task.FromResult(cached);
            }

            Builds++;

            return BuildAndStoreAsync(key, build, cancellationToken);
        }

        private async Task<string> BuildAndStoreAsync(
            string key,
            Func<CancellationToken, Task<string>> build,
            CancellationToken cancellationToken)
        {
            var value = await build(cancellationToken);
            _values[key] = value;

            return value;
        }
    }
}
