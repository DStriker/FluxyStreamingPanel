using Fluxy.Application.Epg.Utils;
using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Outcomes;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Utils;

namespace Fluxy.Application.Epg.Services
{
    /// <summary>
    /// Serves the public programme guide for one playlist: the playlist and subscription state
    /// are checked before the cache or the guide reads, then the installation-wide XMLTV document
    /// is served from the Redis cache or built from the stored guide.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The playlist is access validation only.</b> The 32-character lower-hex identifier must
    /// name an existing subscription whose computed state, at the injected clock, is Active or
    /// Trial. Every refusal - malformed, unknown, expired, owner or group blocked - answers the
    /// same <see cref="EpgGuideAction.NotFound"/>, and no refusal computes a fingerprint or
    /// consults the cache.
    /// </para>
    /// <para>
    /// <b>The guide content and its cache are shared by the installation.</b> After playlist
    /// admission the panel service name is read once from the settings snapshot and used both
    /// for the fingerprint and for the document's <c>generator-info-name</c>. The fingerprint is
    /// computed over every configured stream's selected mapping, display names, logos, source
    /// refresh moments and that service name, so a successful refresh, a mapping change, a stream
    /// edit or a service-name rename changes the key immediately in this process (a settings
    /// write reloads the snapshot eagerly; other processes observe the 30-second snapshot TTL).
    /// The v2 cache prefix keeps old v1 cached XML (which used raw-key channel ids) unreachable
    /// until its TTL expires; no explicit cache delete or settings-to-cache flush is performed.
    /// The cache key prefix is owned here; the cache implementation owns the TTL, single-flight
    /// gate and fail-open degradation.
    /// </para>
    /// </remarks>
    public sealed class EpgGuideService : IEpgGuideService
    {
        /// <summary>Prefix of every Redis guide cache key (v2 for hashed XMLTV channel ids).</summary>
        public const string CacheKeyPrefix = "fluxy:epg:v2:guide:";

        private readonly IEpgDataRepository _data;
        private readonly IEpgGuideCache _cache;
        private readonly ISettingsSnapshotProvider _settings;
        private readonly IEpgChannelIdResolver _channelIds;
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="EpgGuideService"/> class.
        /// </summary>
        /// <param name="data">Repository the access facts and guide rows are read from.</param>
        /// <param name="cache">Fail-open Redis cache the built document is kept in.</param>
        /// <param name="settings">Snapshot provider the panel service name is read from.</param>
        /// <param name="channelIds">Shared cached XMLTV channel-id resolver.</param>
        /// <param name="time">Clock the subscription expiry is composed against.</param>
        public EpgGuideService(
            IEpgDataRepository data,
            IEpgGuideCache cache,
            ISettingsSnapshotProvider settings,
            IEpgChannelIdResolver channelIds,
            TimeProvider time)
        {
            _data = data;
            _cache = cache;
            _settings = settings;
            _channelIds = channelIds;
            _time = time;
        }

        /// <inheritdoc />
        public async Task<EpgGuideOutcome> GetGuideAsync(
            string playlistId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!SubscriptionNormalizer.IsPlaylistId(playlistId))
            {
                return NotFound();
            }

            var access = await _data.GetPlaylistAccessAsync(playlistId, cancellationToken);

            if (access is null)
            {
                return NotFound();
            }

            var status = SubscriptionStatusComposition.Compose(
                access.ExpireAt,
                access.OwnerBlocked,
                access.EffectiveTrial,
                _time.GetUtcNow());

            if (status is not (SubscriptionStatus.Active or SubscriptionStatus.Trial))
            {
                return NotFound();
            }

            // Read the panel service name once after admission and use that same value for both
            // the fingerprint and the generated document; refused playlists never reach here.
            var serviceName = _settings.ApplicationSnapshot.ServiceName;
            var channelRows = await _data.ListGuideChannelsAsync(cancellationToken);
            var fingerprint = EpgGuideFingerprint.Compute(channelRows, serviceName);
            var key = CacheKeyPrefix + fingerprint;

            var xml = await _cache.GetOrAddAsync(
                key,
                async buildToken =>
                {
                    var mappings = channelRows
                        .Select(row => new EpgGuideMapping
                        {
                            SourceId = row.SourceId,
                            ChannelId = row.ChannelKey
                        })
                        .Distinct()
                        .ToList();

                    IReadOnlyList<EpgData> programmes;

                    if (mappings.Count == 0)
                    {
                        programmes = [];
                    }
                    else
                    {
                        programmes = await _data.ListProgrammesAsync(mappings, buildToken);
                    }

                    return EpgXmlTvWriter.Write(channelRows, programmes, serviceName, _channelIds);
                },
                cancellationToken);

            return new EpgGuideOutcome
            {
                Action = EpgGuideAction.Served,
                Xml = xml
            };
        }

        private static EpgGuideOutcome NotFound()
            => new() { Action = EpgGuideAction.NotFound };
    }
}
