using System.Globalization;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Transcoding.Enums;
using Fluxy.Core.Transcoding.Models;
using Fluxy.Core.Transcoding.Utils;
using Fluxy.Core.Vod.Enums;

namespace Fluxy.Application.Streaming.Utils
{
    /// <summary>
    /// Builds every ffmpeg argument list server-side from the configured profile, the stream's
    /// restream input settings and resolved server paths.
    /// </summary>
    /// <remarks>
    /// No public client value becomes an argument. Each element is one argv entry passed through
    /// <c>ArgumentList</c>; no shell ever parses the list. Null profile fields omit their flag
    /// and the copy/default/none sentinels of the transcoding profile emit no flag.
    /// </remarks>
    public static class FfmpegArgumentBuilder
    {
        private static readonly string[] GlobalArguments = ["-hide_banner", "-nostdin", "-loglevel", "warning"];

        /// <summary>Builds the HLS argument list for one Permanent source input.</summary>
        /// <param name="source">Validated stream source.</param>
        /// <param name="profile">Transcoding profile, or null.</param>
        /// <param name="restream">Stream restream input settings.</param>
        /// <param name="hlsDirectory">Server-derived stream HLS directory.</param>
        /// <param name="options">Streaming tunables.</param>
        /// <param name="contentRoot">Content root for local logo path resolution, or null.</param>
        public static IReadOnlyList<string> BuildPermanentHls(
            string source,
            TranscodingProfile? profile,
            RestreamInput restream,
            string hlsDirectory,
            StreamingOptions options,
            string? contentRoot = null)
        {
            var args = new List<string>(GlobalArguments);

            AppendRestream(args, restream);
            args.Add("-i");
            args.Add(source);

            var logo = profile is null ? null : ResolveLogo(profile.LogoUrl, contentRoot);

            if (logo is not null)
            {
                args.Add("-i");
                args.Add(logo);
            }

            AppendProfileAndOutput(args, profile, logo);
            AppendHlsOutput(args, hlsDirectory, options);

            return args;
        }

        /// <summary>Builds the looping concat HLS argument list for a playlist-family stream.</summary>
        /// <param name="playlistFile">Server-written concat list file.</param>
        /// <param name="profile">Transcoding profile, or null.</param>
        /// <param name="restream">Stream restream input settings.</param>
        /// <param name="hlsDirectory">Server-derived stream HLS directory.</param>
        /// <param name="options">Streaming tunables.</param>
        /// <param name="contentRoot">Content root for local logo path resolution, or null.</param>
        public static IReadOnlyList<string> BuildPlaylistHls(
            string playlistFile,
            TranscodingProfile? profile,
            RestreamInput restream,
            string hlsDirectory,
            StreamingOptions options,
            string? contentRoot = null)
        {
            var args = new List<string>(GlobalArguments);

            AppendRestream(args, restream);
            args.Add("-f");
            args.Add("concat");
            args.Add("-safe");
            args.Add("0");
            args.Add("-stream_loop");
            args.Add("-1");
            args.Add("-i");
            args.Add(playlistFile);

            var logo = profile is null ? null : ResolveLogo(profile.LogoUrl, contentRoot);

            if (logo is not null)
            {
                args.Add("-i");
                args.Add(logo);
            }

            AppendProfileAndOutput(args, profile, logo);
            AppendHlsOutput(args, hlsDirectory, options);

            return args;
        }

        /// <summary>Builds the local archive recorder argument list for one stream ingest run.</summary>
        /// <param name="hlsPlaylistPath">Server-derived local generated HLS playlist path.</param>
        /// <param name="ingestDirectory">Server-derived per-run ingest marker directory.</param>
        /// <param name="options">Streaming tunables.</param>
        /// <remarks>
        /// The recorder reads the stream's own generated HLS package (no second upstream pull),
        /// copies without re-encoding and writes short MPEG-TS chunks plus a CSV segment list into
        /// the ingest directory. Both paths are server-derived; control characters and blank
        /// paths are refused rather than passed to the child.
        /// </remarks>
        public static IReadOnlyList<string> BuildArchiveRecorder(
            string hlsPlaylistPath,
            string ingestDirectory,
            StreamingOptions options)
        {
            if (string.IsNullOrWhiteSpace(hlsPlaylistPath)
                || !StreamSourceRules.IsSafeText(hlsPlaylistPath))
            {
                throw new ArgumentException("The recorder playlist path is invalid.", nameof(hlsPlaylistPath));
            }

            if (string.IsNullOrWhiteSpace(ingestDirectory)
                || !StreamSourceRules.IsSafeText(ingestDirectory))
            {
                throw new ArgumentException("The recorder ingest directory is invalid.", nameof(ingestDirectory));
            }

            var args = new List<string>(GlobalArguments);

            args.Add("-live_start_index");
            args.Add("-1");
            args.Add("-i");
            args.Add(hlsPlaylistPath.Trim());
            args.Add("-map");
            args.Add("0:v?");
            args.Add("-map");
            args.Add("0:a?");
            args.Add("-c");
            args.Add("copy");
            args.Add("-f");
            args.Add("segment");
            args.Add("-segment_time");
            args.Add(Math.Max(1, options.ArchiveChunkSeconds).ToString(CultureInfo.InvariantCulture));
            args.Add("-segment_format");
            args.Add("mpegts");
            args.Add("-reset_timestamps");
            args.Add("1");
            args.Add("-segment_start_number");
            args.Add("0");
            args.Add("-segment_list_type");
            args.Add("csv");
            args.Add("-segment_list_flags");
            args.Add("+live");
            args.Add("-segment_list");
            args.Add(Path.Combine(ingestDirectory.Trim(), "segments.csv"));
            args.Add("-y");
            args.Add(Path.Combine(ingestDirectory.Trim(), "chunk_%06d.ts"));

            return args;
        }

        /// <summary>Builds the argument list for one VOD/episode transcode job.</summary>
        /// <param name="profile">Transcoding profile, or null for no profile flags.</param>
        /// <param name="inputPath">Local input file (original or downloaded temp).</param>
        /// <param name="outputPath">Per-run temp output path.</param>
        /// <param name="format">Requested container.</param>
        /// <param name="contentRoot">Content root for local logo path resolution, or null.</param>
        public static IReadOnlyList<string> BuildTranscode(
            TranscodingProfile? profile,
            string inputPath,
            string outputPath,
            VodTranscodeFormat format,
            string? contentRoot = null)
        {
            var args = new List<string>(GlobalArguments);

            args.Add("-i");
            args.Add(inputPath);

            var logo = profile is null ? null : ResolveLogo(profile.LogoUrl, contentRoot);

            if (logo is not null)
            {
                args.Add("-i");
                args.Add(logo);
            }

            AppendProfileAndOutput(args, profile, logo);

            args.Add("-f");
            args.Add(MuxerOf(format));
            args.Add("-y");
            args.Add(outputPath);

            return args;
        }

        /// <summary>Container file extension for a requested transcode format.</summary>
        /// <param name="format">Requested format.</param>
        public static string ExtensionOf(VodTranscodeFormat format) => format switch
        {
            VodTranscodeFormat.Mp4 => "mp4",
            VodTranscodeFormat.Avi => "avi",
            VodTranscodeFormat.Mkv => "mkv",
            VodTranscodeFormat.Mpg => "mpg",
            VodTranscodeFormat.Flv => "flv",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown transcode format.")
        };

        /// <summary>FFmpeg muxer name for a requested transcode format.</summary>
        /// <param name="format">Requested format.</param>
        public static string MuxerOf(VodTranscodeFormat format) => format switch
        {
            VodTranscodeFormat.Mp4 => "mp4",
            VodTranscodeFormat.Avi => "avi",
            VodTranscodeFormat.Mkv => "matroska",
            VodTranscodeFormat.Mpg => "mpeg",
            VodTranscodeFormat.Flv => "flv",
            _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown transcode format.")
        };

        /// <summary>Builds the restream input option arguments.</summary>
        /// <param name="restream">Configured restream settings.</param>
        public static IReadOnlyList<string> BuildRestreamOptions(RestreamInput restream)
        {
            var args = new List<string>();
            AppendRestream(args, restream);
            return args;
        }

        private static void AppendRestream(List<string> args, RestreamInput restream)
        {
            AddSafeOption(args, "-user_agent", restream.UserAgent);
            AddSafeOption(args, "-http_proxy", restream.Proxy);
            AddSafeOption(args, "-cookies", restream.Cookies);

            var headers = StreamSourceRules.NormalizeRestreamHeaders(restream.Headers);

            if (!string.IsNullOrEmpty(headers))
            {
                args.Add("-headers");
                args.Add(headers);
            }
        }

        private static void AddSafeOption(List<string> args, string flag, string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || !StreamSourceRules.IsSafeText(value))
            {
                return;
            }

            args.Add(flag);
            args.Add(value.Trim());
        }

        private static void AppendProfileAndOutput(
            List<string> args,
            TranscodingProfile? profile,
            string? logo)
        {
            var filters = new List<string>();

            if (profile is not null)
            {
                AppendCodecOptions(args, profile);
                AppendBitrateOptions(args, profile);

                if (profile.Width is not null || profile.Height is not null)
                {
                    var width = profile.Width?.ToString(CultureInfo.InvariantCulture) ?? "-1";
                    var height = profile.Height?.ToString(CultureInfo.InvariantCulture) ?? "-1";
                    filters.Add($"scale={width}:{height}");
                }

                if (profile.HasRedaction)
                {
                    filters.Add(
                        $"drawbox=x={profile.RedactionX}:y={profile.RedactionY}:" +
                        $"w={profile.RedactionWidth}:h={profile.RedactionHeight}:" +
                        "color=black@1.0:t=fill");
                }

                if (profile.Framerate is { } framerate)
                {
                    args.Add("-r");
                    args.Add(framerate.ToString(CultureInfo.InvariantCulture));
                }

                if (profile.AudioSampleRate is { } sampleRate)
                {
                    args.Add("-ar");
                    args.Add(sampleRate.ToString(CultureInfo.InvariantCulture));
                }

                if (profile.AudioChannels is { } channels)
                {
                    args.Add("-ac");
                    args.Add(channels.ToString(CultureInfo.InvariantCulture));
                }

                if (profile.Threads is { } threads)
                {
                    args.Add("-threads");
                    args.Add(threads.ToString(CultureInfo.InvariantCulture));
                }

                if (!string.IsNullOrWhiteSpace(profile.AspectRatio))
                {
                    AddSafeOption(args, "-aspect", profile.AspectRatio);
                }
            }

            if (logo is not null)
            {
                var graph = filters.Count == 0
                    ? "[0:v][1:v]overlay=0:0[vout]"
                    : $"[0:v]{string.Join(",", filters)}[vbase];[vbase][1:v]overlay=0:0[vout]";

                args.Add("-filter_complex");
                args.Add(graph);
                args.Add("-map");
                args.Add("[vout]");
                args.Add("-map");
                args.Add("0:a?");
            }
            else
            {
                if (filters.Count > 0)
                {
                    args.Add("-vf");
                    args.Add(string.Join(",", filters));
                }

                args.Add("-map");
                args.Add("0:v?");
                args.Add("-map");
                args.Add("0:a?");
            }
        }

        private static void AppendCodecOptions(List<string> args, TranscodingProfile profile)
        {
            if (TranscodingProfileWireNames.FfmpegVideoCodec(profile.VideoCodec) is { } videoCodec)
            {
                args.Add("-c:v");
                args.Add(videoCodec);
            }

            if (TranscodingProfileWireNames.FfmpegAudioCodec(profile.AudioCodec) is { } audioCodec)
            {
                args.Add("-c:a");
                args.Add(audioCodec);
            }

            if (TranscodingProfileWireNames.FfmpegPreset(profile.Preset) is { } preset)
            {
                args.Add("-preset");
                args.Add(preset);
            }

            if (TranscodingProfileWireNames.FfmpegVideoProfile(profile.VideoProfile) is { } videoProfile)
            {
                args.Add("-profile:v");
                args.Add(videoProfile);
            }
        }

        private static void AppendBitrateOptions(List<string> args, TranscodingProfile profile)
        {
            AddKilobitOption(args, "-b:v", profile.VideoBitrateAvg);
            AddKilobitOption(args, "-b:a", profile.AudioBitrateAvg);
            AddKilobitOption(args, "-minrate", profile.MinBitrateTolerance);
            AddKilobitOption(args, "-maxrate", profile.MaxBitrateTolerance);
            AddKilobitOption(args, "-bufsize", profile.BufferSize);

            if (profile.Crf is { } crf)
            {
                args.Add("-crf");
                args.Add(crf.ToString(CultureInfo.InvariantCulture));
            }
        }

        private static void AddKilobitOption(List<string> args, string flag, int? value)
        {
            if (value is { } number)
            {
                args.Add(flag);
                args.Add(number.ToString(CultureInfo.InvariantCulture) + "k");
            }
        }

        private static string? ResolveLogo(string? logo, string? contentRoot)
        {
            if (string.IsNullOrWhiteSpace(logo) || !StreamSourceRules.IsSafeText(logo))
            {
                return null;
            }

            var trimmed = logo.Trim();

            if (trimmed.Contains("://", StringComparison.Ordinal))
            {
                return StreamSourceRules.TryNormalizeHttpUrl(trimmed, out var url) ? url : null;
            }

            if (Path.IsPathRooted(trimmed))
            {
                try
                {
                    return Path.GetFullPath(trimmed);
                }
                catch (Exception exception) when (exception is ArgumentException
                    or IOException
                    or NotSupportedException
                    or PathTooLongException)
                {
                    return null;
                }
            }

            if (contentRoot is null)
            {
                return null;
            }

            return StreamSourceRules.TryResolveLocalPath(trimmed, contentRoot, out var path) ? path : null;
        }

        private static void AppendHlsOutput(
            List<string> args,
            string hlsDirectory,
            StreamingOptions options)
        {
            args.Add("-f");
            args.Add("hls");
            args.Add("-hls_segment_type");
            args.Add("mpegts");
            args.Add("-hls_time");
            args.Add(options.HlsSegmentSeconds.ToString(CultureInfo.InvariantCulture));
            args.Add("-hls_list_size");
            args.Add(options.HlsListSize.ToString(CultureInfo.InvariantCulture));
            args.Add("-hls_flags");
            args.Add("delete_segments");
            args.Add("-hls_segment_filename");
            args.Add(Path.Combine(hlsDirectory, "seg_%06d.ts"));
            args.Add("-y");
            args.Add(Path.Combine(hlsDirectory, "index.m3u8"));
        }
    }
}
