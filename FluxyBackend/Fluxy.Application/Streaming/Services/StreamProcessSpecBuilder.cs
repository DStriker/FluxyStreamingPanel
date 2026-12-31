using System.Text;
using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Transcoding.Models;
using Fluxy.Core.Transcoding.Repositories;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Repositories;
using Microsoft.Extensions.Hosting;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Builds the server-side generated stream plan and the ffmpeg process specs for Permanent
    /// and the three playlist-family kinds.
    /// </summary>
    /// <remarks>
    /// A plan is captured once per start/restart: Permanent uses ordered scheme-validated
    /// <c>Sources</c>; VodPlaylist uses existing Active VOD items in stored order; FilePlaylist
    /// uses readable local files in stored order; OnlineSeries uses the Active episodes of an
    /// Active series ordered by season, episode and id. Unusable entries are skipped and no
    /// usable entry yields an empty plan the supervisor reports as a stream problem.
    /// </remarks>
    public sealed class StreamProcessSpecBuilder
    {
        private readonly IVodRepository _vods;
        private readonly IEpisodeRepository _episodes;
        private readonly ISeriesRepository _series;
        private readonly ITranscodingProfileRepository _profiles;
        private readonly StreamOutputStore _output;
        private readonly StreamingOptions _options;
        private readonly IHostEnvironment _environment;

        /// <summary>
        /// Initializes a new instance of the <see cref="StreamProcessSpecBuilder"/> class.
        /// </summary>
        public StreamProcessSpecBuilder(
            IVodRepository vods,
            IEpisodeRepository episodes,
            ISeriesRepository series,
            ITranscodingProfileRepository profiles,
            StreamOutputStore output,
            StreamingOptions options,
            IHostEnvironment environment)
        {
            _vods = vods;
            _episodes = episodes;
            _series = series;
            _profiles = profiles;
            _output = output;
            _options = options;
            _environment = environment;
        }

        /// <summary>Builds and captures the plan for one generated stream.</summary>
        /// <param name="stream">Full stream model with its lists.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        public async Task<GeneratedStreamPlan> BuildPlanAsync(
            VideoStream stream,
            CancellationToken cancellationToken = default)
        {
            TranscodingProfile? profile = null;

            if (stream.TranscodingProfileId is { } profileId)
            {
                profile = await _profiles.GetAsync(profileId, cancellationToken);
            }

            if (stream.Type is VideoStreamType.Permanent)
            {
                var sources = new List<string>();

                foreach (var raw in stream.Sources)
                {
                    if (StreamSourceRules.TryNormalizeStreamUrl(raw, out var source))
                    {
                        sources.Add(source);
                    }
                }

                return new GeneratedStreamPlan
                {
                    Type = stream.Type,
                    IsPlaylist = false,
                    Sources = sources,
                    Profile = profile
                };
            }

            var entries = stream.Type switch
            {
                VideoStreamType.VodPlaylist => await BuildVodPlaylistAsync(stream, cancellationToken),
                VideoStreamType.FilePlaylist => BuildFilePlaylist(stream),
                VideoStreamType.OnlineSeries => await BuildSeriesPlaylistAsync(stream, cancellationToken),
                _ => []
            };

            return new GeneratedStreamPlan
            {
                Type = stream.Type,
                IsPlaylist = true,
                PlaylistEntries = entries,
                Profile = profile
            };
        }

        /// <summary>Builds one Permanent source attempt spec, preparing the stream directory.</summary>
        /// <param name="stream">Stream whose profile/restream settings apply.</param>
        /// <param name="plan">Captured plan.</param>
        /// <param name="sourceIndex">Index in <see cref="GeneratedStreamPlan.Sources"/>.</param>
        public StreamProcessSpec BuildPermanentAttemptSpec(
            VideoStream stream,
            GeneratedStreamPlan plan,
            int sourceIndex)
        {
            var hlsDirectory = _output.PrepareAttemptDirectory(stream.Id);
            var source = plan.Sources[sourceIndex];

            var arguments = FfmpegArgumentBuilder.BuildPermanentHls(
                source,
                plan.Profile,
                ToRestream(stream),
                hlsDirectory,
                _options,
                _environment.ContentRootPath);

            return new StreamProcessSpec
            {
                Arguments = arguments,
                WorkingDirectory = _output.StreamDirectory(stream.Id),
                OutputMarker = _output.StreamDirectory(stream.Id)
            };
        }

        /// <summary>
        /// Builds the looping concat process spec, writing the escaped playlist inside the
        /// stream directory, or null when there are no usable entries.
        /// </summary>
        /// <param name="stream">Stream whose profile/restream settings apply.</param>
        /// <param name="plan">Captured plan.</param>
        public StreamProcessSpec? BuildPlaylistSpec(
            VideoStream stream,
            GeneratedStreamPlan plan)
        {
            if (plan.PlaylistEntries.Count == 0)
            {
                return null;
            }

            var hlsDirectory = _output.PrepareAttemptDirectory(stream.Id);
            var listPath = _output.ConcatListPath(stream.Id);
            var builder = new StringBuilder();

            foreach (var entry in plan.PlaylistEntries)
            {
                var escaped = StreamSourceRules.EscapeConcatEntry(entry);
                builder.Append(StreamSourceRules.FormatConcatLine(escaped)).Append('\n');
            }

            Directory.CreateDirectory(_output.StreamDirectory(stream.Id));
            File.WriteAllText(listPath, builder.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            var arguments = FfmpegArgumentBuilder.BuildPlaylistHls(
                listPath,
                plan.Profile,
                ToRestream(stream),
                hlsDirectory,
                _options,
                _environment.ContentRootPath);

            return new StreamProcessSpec
            {
                Arguments = arguments,
                WorkingDirectory = _output.StreamDirectory(stream.Id),
                OutputMarker = _output.StreamDirectory(stream.Id)
            };
        }

        private async Task<IReadOnlyList<string>> BuildVodPlaylistAsync(
            VideoStream stream,
            CancellationToken cancellationToken)
        {
            var entries = new List<string>();

            foreach (var vodId in stream.VodItems)
            {
                var item = await _vods.GetAsync(vodId, cancellationToken);

                if (item is null || item.Status is not VodStatus.Active)
                {
                    continue;
                }

                if (StreamSourceRules.TryNormalizePlaylistEntry(
                    item.Source,
                    _environment.ContentRootPath,
                    out var entry))
                {
                    entries.Add(entry);
                }
            }

            return entries;
        }

        private IReadOnlyList<string> BuildFilePlaylist(VideoStream stream)
        {
            var entries = new List<string>();

            foreach (var file in stream.Files)
            {
                if (!StreamSourceRules.TryResolveLocalPath(
                    file,
                    _environment.ContentRootPath,
                    out var path))
                {
                    continue;
                }

                if (StreamSourceRules.IsReadableFile(path))
                {
                    entries.Add(path);
                }
            }

            return entries;
        }

        private async Task<IReadOnlyList<string>> BuildSeriesPlaylistAsync(
            VideoStream stream,
            CancellationToken cancellationToken)
        {
            if (stream.SeriesId is not { } seriesId)
            {
                return [];
            }

            var series = await _series.GetAsync(seriesId, cancellationToken);

            if (series is null || series.Status is not SeriesStatus.Active)
            {
                return [];
            }

            var episodes = await _episodes.GetActiveForSeriesAsync(seriesId, cancellationToken);
            var entries = new List<string>();

            foreach (var episode in episodes)
            {
                if (StreamSourceRules.TryNormalizePlaylistEntry(
                    episode.Source,
                    _environment.ContentRootPath,
                    out var entry))
                {
                    entries.Add(entry);
                }
            }

            return entries;
        }

        private static RestreamInput ToRestream(VideoStream stream) => new()
        {
            UserAgent = stream.RestreamUserAgent,
            Proxy = stream.RestreamProxy,
            Cookies = stream.RestreamCookies,
            Headers = stream.RestreamHeaders
        };
    }
}
