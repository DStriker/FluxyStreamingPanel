using System.Globalization;
using Fluxy.Application.Playlists.Utils;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Rows;
using Fluxy.Core.Playlists.Utils;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Utils;
using Fluxy.Core.Subscriptions.ReadModels;

namespace Fluxy.Application.Playlists.Utils
{
    /// <summary>
    /// Builds the ordered, host-independent playlist document for one request from the
    /// subscription detail and the active content rows of its effective bouquets.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Gate.</b> The builder returns <c>null</c> when the subscription's effective
    /// capabilities do not admit the requested format family or stream type. The caller
    /// translates that to the neutral <c>auth_failed</c> refusal; unknown slugs and stream types
    /// are refused before this point.
    /// </para>
    /// <para>
    /// <b>Traversal.</b> Effective bouquets in their ordered sequence; inside each bouquet the
    /// fixed kind order video -> audio -> VOD -> series, each kind in the order the repository
    /// returned (junction position, content identifier). A series expands to its active episodes
    /// ordered season, episode, identifier. The first occurrence of a content identifier wins
    /// and later duplicates across bouquets are skipped.
    /// </para>
    /// <para>
    /// <b>Effective stream types (D22).</b> A Permanent video stream uses the requested stream
    /// type; every OnDemand/OnlineSeries/VodPlaylist/FilePlaylist video stream and an OnDemand
    /// audio stream is TS-only; a Redirect video or audio stream keeps its original type - HLS
    /// when the first source URL's path ends <c>.m3u8</c>, otherwise TS.
    /// </para>
    /// </remarks>
    public static class PlaylistDocumentBuilder
    {
        /// <summary>
        /// Builds the playlist document, or returns <c>null</c> when the effective capability
        /// gate refuses the requested family or stream type.
        /// </summary>
        /// <param name="subscription">Subscription detail read for the request.</param>
        /// <param name="format">Canonical catalog descriptor of the requested format.</param>
        /// <param name="requestedStreamType">Requested stream type after defaults.</param>
        /// <param name="enigma2BouquetName">Configured Enigma2 bouquet name from settings.</param>
        /// <param name="videos">Running video stream rows of the effective bouquets.</param>
        /// <param name="audios">Running audio stream rows of the effective bouquets.</param>
        /// <param name="vods">Active on-demand rows of the effective bouquets.</param>
        /// <param name="series">Active series rows of the effective bouquets.</param>
        /// <param name="episodes">Active episodes of the visible series.</param>
        /// <param name="channelIds">Shared cached XMLTV channel-id resolver.</param>
        public static PlaylistDocument? Build(
            SubscriptionDetail subscription,
            PlaylistFormatDescriptor format,
            PlaylistStreamType requestedStreamType,
            string enigma2BouquetName,
            IReadOnlyList<PlaylistVideoStreamRow> videos,
            IReadOnlyList<PlaylistAudioStreamRow> audios,
            IReadOnlyList<PlaylistVodRow> vods,
            IReadOnlyList<PlaylistSeriesRow> series,
            IReadOnlyList<PlaylistEpisodeRow> episodes,
            IEpgChannelIdResolver channelIds)
        {
            var effective = PlaylistCapability.Effective(subscription);

            if (!PlaylistCapability.IsFamilyAllowed(
                    effective.SupportsM3u,
                    effective.SupportsEnigma2,
                    format.Family)
                || !PlaylistCapability.IsStreamTypeAllowed(effective.OutputFormats, requestedStreamType))
            {
                return null;
            }

            var playlistId = subscription.PlaylistId ?? string.Empty;
            var entries = new List<PlaylistEntry>();
            var seenContentIds = new HashSet<Guid>();
            var episodesBySeries = GroupEpisodes(episodes);

            foreach (var bouquetId in effective.BouquetIds)
            {
                foreach (var row in videos)
                {
                    if (row.BouquetId != bouquetId || !seenContentIds.Add(row.Id))
                    {
                        continue;
                    }

                    var streamType = EffectiveVideoStreamType(row.Type, row.FirstSource, requestedStreamType);

                    entries.Add(new PlaylistEntry
                    {
                        Kind = PlaylistEntryKind.VideoStream,
                        ContentId = row.Id,
                        Name = PlaylistText.Normalize(row.Name),
                        Category = PlaylistText.Normalize(row.CategoryName),
                        LogoUrl = PlaylistText.NormalizeOrNull(row.LogoUrl),
                        EpgChannelId = VideoStreamEpg.Configured(row.EpgSourceId, row.EpgChannelKey)
                            ? channelIds.Resolve(row.EpgSourceId!.Value, row.EpgChannelKey!)
                            : null,
                        Enigma2Sid = PlaylistText.NormalizeOrNull(row.Enigma2Sid),
                        StreamType = streamType,
                        RelativeLinkPath = StreamLink("live", playlistId, row.Id, streamType)
                    });
                }

                foreach (var row in audios)
                {
                    if (row.BouquetId != bouquetId || !seenContentIds.Add(row.Id))
                    {
                        continue;
                    }

                    var streamType = EffectiveAudioStreamType(row.Type, row.FirstSource, requestedStreamType);

                    entries.Add(new PlaylistEntry
                    {
                        Kind = PlaylistEntryKind.AudioStream,
                        ContentId = row.Id,
                        Name = PlaylistText.Normalize(row.Name),
                        Category = PlaylistText.Normalize(row.CategoryName),
                        LogoUrl = PlaylistText.NormalizeOrNull(row.LogoUrl),
                        Enigma2Sid = PlaylistText.NormalizeOrNull(row.Enigma2Sid),
                        StreamType = streamType,
                        RelativeLinkPath = StreamLink("audio", playlistId, row.Id, streamType)
                    });
                }

                foreach (var row in vods)
                {
                    if (row.BouquetId != bouquetId || !seenContentIds.Add(row.Id))
                    {
                        continue;
                    }

                    entries.Add(new PlaylistEntry
                    {
                        Kind = PlaylistEntryKind.Vod,
                        ContentId = row.Id,
                        Name = PlaylistText.Normalize(row.Name),
                        Category = PlaylistText.Normalize(row.CategoryName),
                        LogoUrl = PlaylistText.NormalizeOrNull(row.PosterUrl),
                        RelativeLinkPath = $"/vod/{playlistId}/{row.Id:D}"
                    });
                }

                foreach (var row in series)
                {
                    if (row.BouquetId != bouquetId || !seenContentIds.Add(row.Id))
                    {
                        continue;
                    }

                    if (!episodesBySeries.TryGetValue(row.Id, out var seriesEpisodes))
                    {
                        continue;
                    }

                    var seriesName = PlaylistText.Normalize(row.Name);
                    var category = PlaylistText.Normalize(row.CategoryName);
                    var seriesPoster = PlaylistText.NormalizeOrNull(row.PosterUrl);

                    foreach (var episode in seriesEpisodes)
                    {
                        var fallbackName = string.Create(
                            CultureInfo.InvariantCulture,
                            $"{seriesName} S{episode.SeasonNumber:D2}E{episode.EpisodeNumber:D2}");

                        entries.Add(new PlaylistEntry
                        {
                            Kind = PlaylistEntryKind.Episode,
                            ContentId = episode.Id,
                            Name = PlaylistText.Normalize(
                                string.IsNullOrWhiteSpace(episode.Name) ? fallbackName : episode.Name),
                            Category = category,
                            LogoUrl = PlaylistText.NormalizeOrNull(episode.ImageUrl) ?? seriesPoster,
                            RelativeLinkPath = $"/series/{playlistId}/{episode.Id:D}",
                            SeasonNumber = episode.SeasonNumber,
                            EpisodeNumber = episode.EpisodeNumber
                        });
                    }
                }
            }

            return new PlaylistDocument
            {
                PlaylistId = playlistId,
                Slug = format.Slug,
                RequestedStreamType = requestedStreamType,
                Enigma2BouquetName = PlaylistText.Normalize(enigma2BouquetName),
                Entries = entries
            };
        }

        /// <summary>
        /// Computes the effective stream type of one video stream link per the D22 fallback.
        /// </summary>
        /// <param name="type">Stored video stream kind.</param>
        /// <param name="firstSource">First source URL in position order, or null.</param>
        /// <param name="requested">Stream type the playlist request asked for.</param>
        public static PlaylistStreamType EffectiveVideoStreamType(
            VideoStreamType type,
            string? firstSource,
            PlaylistStreamType requested) => type switch
            {
                VideoStreamType.Permanent => requested,
                VideoStreamType.Redirect => RedirectStreamType(firstSource),
                _ => PlaylistStreamType.Ts
            };

        /// <summary>
        /// Computes the effective stream type of one audio stream link per the D22 fallback.
        /// </summary>
        /// <param name="type">Stored audio stream kind.</param>
        /// <param name="firstSource">First source URL in position order, or null.</param>
        /// <param name="requested">Stream type the playlist request asked for.</param>
        public static PlaylistStreamType EffectiveAudioStreamType(
            AudioStreamType type,
            string? firstSource,
            PlaylistStreamType requested) => type switch
            {
                AudioStreamType.Redirect => RedirectStreamType(firstSource),
                _ => PlaylistStreamType.Ts
            };

        private static PlaylistStreamType RedirectStreamType(string? firstSource)
        {
            if (string.IsNullOrWhiteSpace(firstSource))
            {
                return PlaylistStreamType.Ts;
            }

            var path = firstSource.Trim();
            var cut = path.IndexOfAny(['?', '#']);

            if (cut >= 0)
            {
                path = path[..cut];
            }

            return path.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase)
                ? PlaylistStreamType.Hls
                : PlaylistStreamType.Ts;
        }

        private static string StreamLink(
            string prefix,
            string playlistId,
            Guid streamId,
            PlaylistStreamType streamType)
            => $"/{prefix}/{playlistId}/{streamId:D}/{PlaylistStreamTypes.WireName(streamType)}";

        private static Dictionary<Guid, List<PlaylistEpisodeRow>> GroupEpisodes(
            IReadOnlyList<PlaylistEpisodeRow> episodes)
        {
            var grouped = new Dictionary<Guid, List<PlaylistEpisodeRow>>();

            foreach (var episode in episodes)
            {
                if (!grouped.TryGetValue(episode.SeriesId, out var list))
                {
                    list = [];
                    grouped[episode.SeriesId] = list;
                }

                list.Add(episode);
            }

            return grouped;
        }
    }
}
