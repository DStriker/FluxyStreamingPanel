using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Fluxy.Core.Streaming.Options;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Owns the server-derived generated output layout under <c>Streaming:OutputRoot</c>, the
    /// readiness/segment checks, safe HLS segment resolution and sessionized playlist rewriting.
    /// </summary>
    /// <remarks>
    /// Every path is derived from a canonical GUID and server paths only; no route or query value
    /// ever becomes a file path. Segment names are accepted only when they match
    /// <c>^seg_[0-9]{6}\.ts$</c> and resolve inside the stream's own HLS directory.
    /// </remarks>
    public sealed class StreamOutputStore
    {
        private static readonly Regex SegmentPattern = new(
            @"^seg_[0-9]{6,12}\.ts$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private readonly StreamingOptions _options;

        /// <summary>
        /// Initializes a new instance of the <see cref="StreamOutputStore"/> class.
        /// </summary>
        public StreamOutputStore(StreamingOptions options)
        {
            _options = options;
        }

        /// <summary>Root directory of generated stream packages.</summary>
        public string StreamsRoot => Path.Combine(_options.OutputRoot, "streams");

        /// <summary>Root directory of per-run transcode temp directories.</summary>
        public string TranscodeTempRoot => Path.Combine(_options.OutputRoot, ".tmp", "transcodes");

        /// <summary>Per-stream output directory, also used as the managed-process marker.</summary>
        public string StreamDirectory(Guid streamId)
            => Path.Combine(_options.OutputRoot, "streams", streamId.ToString("N"));

        /// <summary>Per-stream HLS package directory.</summary>
        public string HlsDirectory(Guid streamId)
            => Path.Combine(StreamDirectory(streamId), "hls");

        /// <summary>Path of the stream playlist.</summary>
        public string PlaylistPath(Guid streamId)
            => Path.Combine(HlsDirectory(streamId), "index.m3u8");

        /// <summary>Path of the server-written concat list inside the stream directory.</summary>
        public string ConcatListPath(Guid streamId)
            => Path.Combine(StreamDirectory(streamId), "playlist.txt");

        /// <summary>Cleans the stream directory and recreates the HLS directory for one attempt.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <returns>The fresh HLS directory path.</returns>
        public string PrepareAttemptDirectory(Guid streamId)
        {
            CleanStreamDirectory(streamId);

            var hls = HlsDirectory(streamId);
            Directory.CreateDirectory(hls);

            return hls;
        }

        /// <summary>Deletes a stream's generated output directory, best effort.</summary>
        /// <param name="streamId">Stream identifier.</param>
        public void CleanStreamDirectory(Guid streamId)
        {
            var directory = StreamDirectory(streamId);

            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }
        }

        /// <summary>Deletes every stale transcode run directory at startup.</summary>
        public void CleanTranscodeTemps()
        {
            try
            {
                if (Directory.Exists(TranscodeTempRoot))
                {
                    foreach (var directory in Directory.EnumerateDirectories(TranscodeTempRoot))
                    {
                        try
                        {
                            Directory.Delete(directory, recursive: true);
                        }
                        catch (Exception exception) when (exception is IOException
                            or UnauthorizedAccessException)
                        {
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException)
            {
            }
        }

        /// <summary>Per-run transcode temp directory.</summary>
        public string TranscodeRunDirectory(Guid runId)
            => Path.Combine(TranscodeTempRoot, runId.ToString("N"));

        /// <summary>Final managed output directory for one VOD item or episode.</summary>
        public string TranscodeOutputDirectory(bool isEpisode, Guid itemId)
            => Path.Combine(
                _options.OutputRoot,
                "transcodes",
                isEpisode ? "episodes" : "vod",
                itemId.ToString("N"));

        /// <summary>Final managed output path for one transcode run.</summary>
        public string TranscodeOutputPath(
            bool isEpisode,
            Guid itemId,
            Guid runId,
            string extension)
            => Path.Combine(
                TranscodeOutputDirectory(isEpisode, itemId),
                $"{runId:N}.{extension}");

        /// <summary>Whether a stored source path is a managed output under the item's own transcode directory.</summary>
        /// <param name="source">Stored source path to test.</param>
        /// <param name="isEpisode">Whether the owner is an episode.</param>
        /// <param name="itemId">Owner identifier.</param>
        public bool IsManagedTranscodeOutput(string? source, bool isEpisode, Guid itemId)
        {
            if (string.IsNullOrWhiteSpace(source)
                || source.IndexOfAny(['\r', '\n', '\0']) >= 0)
            {
                return false;
            }

            try
            {
                var root = Path.GetFullPath(TranscodeOutputDirectory(isEpisode, itemId));
                var candidate = Path.GetFullPath(source.Trim());

                return IsUnder(candidate, root)
                    && !string.Equals(candidate, root, PathComparison);
            }
            catch (Exception exception) when (exception is ArgumentException
                or IOException
                or NotSupportedException
                or PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>
        /// Waits until the stream playlist lists at least one complete (non-empty) segment.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="timeout">How long to wait.</param>
        /// <param name="cancellationToken">Token cancelled by the caller.</param>
        public async Task<bool> WaitForReadyAsync(
            Guid streamId,
            TimeSpan timeout,
            CancellationToken cancellationToken = default)
        {
            if (await IsReadyAsync(streamId, cancellationToken))
            {
                return true;
            }

            if (timeout <= TimeSpan.Zero)
            {
                return false;
            }

            var deadline = DateTimeOffset.UtcNow + timeout;

            while (DateTimeOffset.UtcNow < deadline)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }

                if (await IsReadyAsync(streamId, cancellationToken))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Whether the playlist lists at least one segment file that exists and is non-empty.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the read.</param>
        public async Task<bool> IsReadyAsync(Guid streamId, CancellationToken cancellationToken = default)
        {
            var playlist = await ReadPlaylistAsync(streamId, cancellationToken);

            if (playlist is null)
            {
                return false;
            }

            var numbers = ExtractSegmentNumbers(playlist);

            if (numbers.Count == 0)
            {
                return false;
            }

            foreach (var number in numbers)
            {
                if (!TryResolveSegment(streamId, SegmentName(number), out var path))
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(path);

                    if (info.Exists && info.Length > 0)
                    {
                        return true;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                }
            }

            return false;
        }

        /// <summary>Reads the stream playlist with shared deletion-friendly access.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="cancellationToken">Token to cancel the read.</param>
        public async Task<string?> ReadPlaylistAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var path = PlaylistPath(streamId);

                if (!File.Exists(path))
                {
                    return null;
                }

                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete,
                    4096,
                    FileOptions.Asynchronous | FileOptions.SequentialScan);
                using var reader = new StreamReader(stream, Encoding.UTF8);

                return await reader.ReadToEndAsync(cancellationToken);
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                return null;
            }
        }

        /// <summary>Extracts the safe segment numbers a playlist lists, in listed order.</summary>
        /// <param name="playlist">Playlist text.</param>
        public IReadOnlyList<int> ExtractSegmentNumbers(string? playlist)
        {
            if (string.IsNullOrEmpty(playlist))
            {
                return [];
            }

            var numbers = new List<int>();

            foreach (var raw in playlist.Split('\n'))
            {
                var line = raw.Trim();

                if (line.Length == 0 || line.StartsWith('#'))
                {
                    continue;
                }

                if (SegmentPattern.IsMatch(line)
                    && line.Length > 7
                    && int.TryParse(
                        line.AsSpan(4, line.Length - 7),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var number))
                {
                    numbers.Add(number);
                }
            }

            return numbers;
        }

        /// <summary>Segment file name for one number.</summary>
        /// <param name="number">Segment number.</param>
        public static string SegmentName(int number)
            => $"seg_{number:D6}.ts";

        /// <summary>
        /// Validates a segment route value and resolves its file inside the stream's HLS
        /// directory, rejecting traversal and symlink escape.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="segment">Raw route segment.</param>
        /// <param name="path">Resolved file path when valid.</param>
        public bool TryResolveSegment(Guid streamId, string segment, out string path)
        {
            path = string.Empty;

            if (string.IsNullOrEmpty(segment) || !SegmentPattern.IsMatch(segment))
            {
                return false;
            }

            try
            {
                var hls = Path.GetFullPath(HlsDirectory(streamId));
                var candidate = Path.GetFullPath(Path.Combine(hls, segment));

                if (!IsUnder(candidate, hls))
                {
                    return false;
                }

                if (File.Exists(candidate))
                {
                    var info = new FileInfo(candidate);

                    if (info.LinkTarget is not null)
                    {
                        var target = info.ResolveLinkTarget(returnFinalTarget: true);

                        if (target is null || !IsUnder(Path.GetFullPath(target.FullName), hls))
                        {
                            return false;
                        }
                    }
                }

                path = candidate;
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException
                or IOException
                or NotSupportedException
                or PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>
        /// Rewrites every safe segment line to carry the session and preserved access query;
        /// comment lines stay untouched and unsafe non-comment lines are dropped.
        /// </summary>
        /// <param name="playlist">Original playlist text.</param>
        /// <param name="connectionId">Connection row identifier used as the session.</param>
        /// <param name="accessQuery">Sanitized access query fragment, or null.</param>
        public string RewritePlaylist(string playlist, Guid connectionId, string? accessQuery)
        {
            var builder = new StringBuilder();
            var session = connectionId.ToString("D");
            var suffix = string.IsNullOrEmpty(accessQuery)
                ? $"?session={session}"
                : $"?session={session}&{accessQuery}";

            foreach (var raw in playlist.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n'))
            {
                var line = raw.Trim();

                if (line.Length == 0)
                {
                    continue;
                }

                if (line.StartsWith('#'))
                {
                    builder.Append(line).Append('\n');
                    continue;
                }

                if (!SegmentPattern.IsMatch(line))
                {
                    continue;
                }

                builder.Append(line).Append(suffix).Append('\n');
            }

            return builder.ToString();
        }

        /// <summary>Opens a segment file with shared deletion-friendly read access.</summary>
        /// <param name="path">Resolved segment path.</param>
        public static FileStream OpenSegmentRead(string path)
            => new(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                81920,
                FileOptions.Asynchronous | FileOptions.SequentialScan);

        private static StringComparison PathComparison =>
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

        private static bool IsUnder(string candidate, string directory)
        {
            var prefix = directory.EndsWith(Path.DirectorySeparatorChar)
                ? directory
                : directory + Path.DirectorySeparatorChar;

            return candidate.StartsWith(prefix, PathComparison);
        }
    }
}
