namespace Fluxy.Core.Epg.Interfaces
{
    /// <summary>
    /// Resolves XMLTV channel ids through one shared process-scoped memo.
    /// </summary>
    /// <remarks>
    /// Values are deterministic and immutable, so the memo never needs invalidation; eviction is
    /// memory hygiene only and recomputing a pair yields the same id. Every production caller
    /// goes through this contract rather than calling <c>EpgChannelId.For</c> directly.
    /// </remarks>
    public interface IEpgChannelIdResolver
    {
        /// <summary>Resolves the XMLTV channel id for one exact source and channel-key pair.</summary>
        /// <param name="sourceId">Guide source identifier.</param>
        /// <param name="channelKey">Raw stored channel key, exact ordinal and case-sensitive.</param>
        string Resolve(Guid sourceId, string channelKey);
    }
}
