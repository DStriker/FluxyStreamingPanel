using Fluxy.Application.Playlists.Utils;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Interfaces;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Outcomes;
using Fluxy.Core.Playlists.Repositories;
using Fluxy.Core.Playlists.Utils;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Subscriptions.Repositories;

namespace Fluxy.Application.Playlists.Services
{
    /// <summary>
    /// Serves one public playlist download request: validates the requested format and stream
    /// type, resolves the subscription's effective capabilities, builds the ordered document,
    /// keys the fail-open Redis cache with its fingerprint and returns the rendered body or a
    /// neutral refusal.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The guard already admitted the request.</b> The public-API guard ran before this
    /// service and refused unknown, expired, blocked, blacklisted, throttled and flag-denied
    /// playlists. The subscription access read here is the guard's own source of truth and is
    /// re-read defensively; a missing row answers the same neutral refusal.
    /// </para>
    /// <para>
    /// <b>Refusals before the cache.</b> An unknown slug, an unknown stream type, a plan-less or
    /// plan-attached subscription whose effective capabilities refuse the requested family or
    /// stream type all return immediately with a neutral failure reason and never touch the
    /// cache, so nothing is negatively cached. The document is built per request to compute its
    /// fingerprint; a cache hit skips only the rendering, and the fingerprint moves immediately
    /// when any output-affecting value changes.
    /// </para>
    /// </remarks>
    public sealed class PlaylistService : IPlaylistService
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IPlaylistRepository _playlist;
        private readonly IPlaylistCache _cache;
        private readonly ISettingsSnapshotProvider _settings;
        private readonly IEpgChannelIdResolver _channelIds;

        /// <summary>
        /// Initializes a new instance of the <see cref="PlaylistService"/> class.
        /// </summary>
        /// <param name="subscriptions">Subscription repository for access facts and effective bouquets.</param>
        /// <param name="playlist">Content repository the document rows are read from.</param>
        /// <param name="cache">Fail-open Redis cache the rendered body is kept in.</param>
        /// <param name="settings">Settings snapshot for the service name and Enigma2 bouquet name.</param>
        /// <param name="channelIds">Shared cached XMLTV channel-id resolver.</param>
        public PlaylistService(
            ISubscriptionRepository subscriptions,
            IPlaylistRepository playlist,
            IPlaylistCache cache,
            ISettingsSnapshotProvider settings,
            IEpgChannelIdResolver channelIds)
        {
            _subscriptions = subscriptions;
            _playlist = playlist;
            _cache = cache;
            _settings = settings;
            _channelIds = channelIds;
        }

        /// <inheritdoc />
        public async Task<PlaylistOutcome> GetPlaylistAsync(
            PlaylistRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var requestedSlug = string.IsNullOrWhiteSpace(request.PlaylistType)
                ? PlaylistFormatCatalog.DefaultSlug
                : request.PlaylistType;

            if (!PlaylistFormatCatalog.TryGet(requestedSlug, out var format))
            {
                return Refused(ApiRequestFailureReason.UnknownId);
            }

            var requestedStreamType = PlaylistStreamTypes.Default;

            if (!string.IsNullOrWhiteSpace(request.StreamType)
                && !PlaylistStreamTypes.TryParse(request.StreamType, out requestedStreamType))
            {
                return Refused(ApiRequestFailureReason.UnknownId);
            }

            var access = await _subscriptions.GetPublicAccessAsync(
                request.PlaylistId,
                magMac: null,
                playToken: null,
                cancellationToken);

            if (access is null)
            {
                return Refused(ApiRequestFailureReason.UnknownId);
            }

            var subscription = await _subscriptions.GetAsync(access.Id, cancellationToken);

            if (subscription is null)
            {
                return Refused(ApiRequestFailureReason.UnknownId);
            }

            if (!PlaylistCapability.IsAllowed(subscription, format.Family, requestedStreamType))
            {
                return Refused(ApiRequestFailureReason.AuthFailed);
            }

            var effective = PlaylistCapability.Effective(subscription);

            var videos = await _playlist.ListVideoStreamsAsync(effective.BouquetIds, cancellationToken);
            var audios = await _playlist.ListAudioStreamsAsync(effective.BouquetIds, cancellationToken);
            var vods = await _playlist.ListVodItemsAsync(effective.BouquetIds, cancellationToken);
            var series = await _playlist.ListSeriesAsync(effective.BouquetIds, cancellationToken);
            var seriesIds = series.Select(row => row.Id).Distinct().ToList();
            var episodes = await _playlist.ListActiveEpisodesAsync(seriesIds, cancellationToken);

            var document = PlaylistDocumentBuilder.Build(
                subscription,
                format,
                requestedStreamType,
                _settings.ApplicationSnapshot.Enigma2BouquetName,
                videos,
                audios,
                vods,
                series,
                episodes,
                _channelIds);

            if (document is null)
            {
                return Refused(ApiRequestFailureReason.AuthFailed);
            }

            var fingerprint = PlaylistFingerprint.Compute(document);
            var key = PlaylistCacheKey.Build(
                request.BaseUrl,
                document.PlaylistId,
                format.Slug,
                requestedStreamType,
                fingerprint);

            var body = await _cache.GetOrAddAsync(
                key,
                PlaylistCacheTtl.Duration,
                token =>
                {
                    token.ThrowIfCancellationRequested();

                    return Task.FromResult(PlaylistRenderer.Render(document, request.BaseUrl));
                },
                cancellationToken);

            var streamName = PlaylistStreamTypes.WireName(requestedStreamType);
            var (fileName, asciiFileName) = PlaylistFileName.Build(
                _settings.ApplicationSnapshot.ServiceName,
                document.PlaylistId,
                format.Slug,
                streamName,
                format.Extension);

            return new PlaylistOutcome
            {
                Found = true,
                Body = body,
                ContentType = format.MediaType,
                FileName = fileName,
                AsciiFileName = asciiFileName
            };
        }

        private static PlaylistOutcome Refused(ApiRequestFailureReason reason) => new()
        {
            Found = false,
            FailureReason = reason
        };
    }
}
