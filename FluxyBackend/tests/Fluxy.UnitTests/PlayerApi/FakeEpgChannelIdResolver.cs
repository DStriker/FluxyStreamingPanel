using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>Delegate XMLTV channel-id resolver that defaults to the real algorithm.</summary>
    internal sealed class FakeEpgChannelIdResolver : IEpgChannelIdResolver
    {
        private readonly Func<Guid, string, string>? _resolve;

        public FakeEpgChannelIdResolver(Func<Guid, string, string>? resolve = null)
        {
            _resolve = resolve;
        }

        public int Calls { get; private set; }

        public string Resolve(Guid sourceId, string channelKey)
        {
            Calls++;

            return _resolve is null
                ? EpgChannelId.For(sourceId, channelKey)
                : _resolve(sourceId, channelKey);
        }
    }
}
