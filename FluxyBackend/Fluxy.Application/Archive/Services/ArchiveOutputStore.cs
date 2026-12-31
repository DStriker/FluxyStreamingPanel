using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Fluxy.Application.Archive.Utils;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Streaming.Options;

namespace Fluxy.Application.Archive.Services
{
    /// <summary>
    /// Owns the server-derived archive storage layout under <c>{OutputRoot}/archive</c>, the
    /// ingest marker directories, safe path resolution, atomic manifest read/write/validation
    /// and committed-tail truncation.
    /// </summary>
    /// <remarks>
    /// Every directory and file name is derived from a canonical GUID or a validated ingest chunk
    /// name; no route, request or arbitrary database string becomes a filesystem path. Paths are
    /// canonicalized and checked for containment under their owning directory before use.
    /// </remarks>
    public sealed class ArchiveOutputStore
    {
        private static readonly Regex ChunkPattern = new(
            @"^chunk_[0-9]{6,12}\.ts$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex RecordingFilePattern = new(
            @"^([0-9a-fA-F]{32})\.ts(\.json)?$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly Regex TempManifestPattern = new(
            @"^([0-9a-fA-F]{32})\.ts\.json\.tmp-[0-9a-fA-F]{32}$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            WriteIndented = false
        };

        private readonly StreamingOptions _options;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveOutputStore"/> class.
        /// </summary>
        public ArchiveOutputStore(StreamingOptions options)
        {
            _options = options;
        }

        /// <summary>Root directory of archive storage, derived from <c>OutputRoot</c>.</summary>
        public string ArchiveRoot => Path.Combine(_options.OutputRoot, "archive");

        /// <summary>Root of per-run ingest marker directories.</summary>
        public string IngestRoot => Path.Combine(ArchiveRoot, ".ingest");

        /// <summary>Root of per-stream archive recording directories.</summary>
        public string StreamsRoot => Path.Combine(ArchiveRoot, "streams");

        /// <summary>Per-stream ingest marker directory; also the managed process output marker.</summary>
        public string IngestDirectory(Guid streamId)
            => Path.Combine(IngestRoot, streamId.ToString("N"));

        /// <summary>Per-stream recording directory.</summary>
        public string RecordingDirectory(Guid streamId)
            => Path.Combine(ArchiveRoot, "streams", streamId.ToString("N"), "recordings");

        /// <summary>Derived media path of one recording.</summary>
        public string RecordingPath(Guid streamId, Guid recordingId)
            => Path.Combine(RecordingDirectory(streamId), recordingId.ToString("N") + ".ts");

        /// <summary>Derived sidecar manifest path of one recording.</summary>
        public string ManifestPath(Guid streamId, Guid recordingId)
            => RecordingPath(streamId, recordingId) + ".json";

        /// <summary>Path of the segment CSV inside one ingest directory.</summary>
        public static string SegmentsCsvPath(string ingestDirectory)
            => Path.Combine(ingestDirectory, "segments.csv");

        /// <summary>Recreates a clean ingest directory for one recorder run.</summary>
        /// <param name="streamId">Stream identifier.</param>
        public string PrepareIngestDirectory(Guid streamId)
        {
            var directory = IngestDirectory(streamId);
            CleanIngestDirectory(streamId);

            try
            {
                Directory.CreateDirectory(directory);
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }

            return directory;
        }

        /// <summary>Deletes one stream's ingest directory, best effort.</summary>
        /// <param name="streamId">Stream identifier.</param>
        public void CleanIngestDirectory(Guid streamId)
        {
            try
            {
                var directory = IngestDirectory(streamId);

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

        /// <summary>Deletes every stale ingest directory, best effort.</summary>
        public void CleanAllIngest()
        {
            try
            {
                if (!Directory.Exists(IngestRoot))
                {
                    return;
                }

                foreach (var directory in Directory.EnumerateDirectories(IngestRoot))
                {
                    DeleteDirectoryQuietly(directory);
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }
        }

        /// <summary>Deletes stale ingest directories whose stream is not in the keep set.</summary>
        /// <param name="keepStreamIds">Streams with a live or persisted recorder.</param>
        public void CleanStaleIngest(IReadOnlySet<Guid> keepStreamIds)
        {
            try
            {
                if (!Directory.Exists(IngestRoot))
                {
                    return;
                }

                foreach (var directory in Directory.EnumerateDirectories(IngestRoot))
                {
                    var name = Path.GetFileName(directory);

                    if (!Guid.TryParseExact(name, "N", out var streamId)
                        || !keepStreamIds.Contains(streamId))
                    {
                        DeleteDirectoryQuietly(directory);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }
        }

        /// <summary>
        /// Resolves a chunk file name inside the ingest directory, rejecting traversal and any
        /// name not matching <c>chunk_NNNNNN.ts</c>.
        /// </summary>
        /// <param name="ingestDirectory">Per-run ingest directory.</param>
        /// <param name="fileName">Candidate file name from the segment CSV.</param>
        /// <param name="path">Resolved absolute path when valid.</param>
        public bool TryResolveChunkPath(string ingestDirectory, string? fileName, out string path)
        {
            path = string.Empty;

            if (string.IsNullOrEmpty(fileName) || !ChunkPattern.IsMatch(fileName))
            {
                return false;
            }

            try
            {
                var root = Path.GetFullPath(ingestDirectory);
                var candidate = Path.GetFullPath(Path.Combine(root, fileName));

                if (!IsUnder(candidate, root))
                {
                    return false;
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
        /// Resolves a recording's derived media and manifest paths with containment checks.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="recordingId">Recording identifier.</param>
        /// <param name="paths">Resolved paths when valid.</param>
        public bool TryResolveRecordingPaths(
            Guid streamId,
            Guid recordingId,
            out ArchiveRecordingPaths? paths)
        {
            paths = null;

            if (streamId == Guid.Empty || recordingId == Guid.Empty)
            {
                return false;
            }

            try
            {
                var directory = Path.GetFullPath(RecordingDirectory(streamId));
                var media = Path.GetFullPath(RecordingPath(streamId, recordingId));
                var manifest = Path.GetFullPath(ManifestPath(streamId, recordingId));

                if (!IsUnder(media, directory) || !IsUnder(manifest, directory))
                {
                    return false;
                }

                paths = new ArchiveRecordingPaths
                {
                    MediaPath = media,
                    ManifestPath = manifest
                };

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
        /// Writes one manifest atomically (temp file in the same directory then replace/move).
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="recordingId">Recording identifier.</param>
        /// <param name="manifest">Manifest to persist.</param>
        /// <param name="cancellationToken">Token to cancel the write.</param>
        public async Task<bool> WriteManifestAsync(
            Guid streamId,
            Guid recordingId,
            ArchiveManifest manifest,
            CancellationToken cancellationToken = default)
        {
            if (!TryResolveRecordingPaths(streamId, recordingId, out var paths) || paths is null)
            {
                return false;
            }

            var temp = paths.ManifestPath + ".tmp-" + Guid.NewGuid().ToString("N");

            try
            {
                var directory = Path.GetDirectoryName(paths.ManifestPath);

                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, JsonOptions);
                await File.WriteAllBytesAsync(temp, bytes, cancellationToken);
                File.Move(temp, paths.ManifestPath, overwrite: true);
                return true;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException
                or ArgumentException)
            {
                TryDeleteFile(temp);
                return false;
            }
            catch (OperationCanceledException)
            {
                TryDeleteFile(temp);
                throw;
            }
        }

        /// <summary>
        /// Reads and structurally validates one recording's manifest and media file.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="recordingId">Recording identifier.</param>
        /// <param name="paths">Resolved media/manifest paths when valid.</param>
        /// <param name="manifest">Validated manifest when valid.</param>
        /// <param name="totalBytes">Committed byte total when valid.</param>
        public bool TryLoadValidRecording(
            Guid streamId,
            Guid recordingId,
            out ArchiveRecordingPaths? paths,
            out ArchiveManifest? manifest,
            out long totalBytes)
        {
            paths = null;
            manifest = null;
            totalBytes = 0;

            if (!TryResolveRecordingPaths(streamId, recordingId, out paths) || paths is null)
            {
                return false;
            }

            try
            {
                if (!File.Exists(paths.ManifestPath) || !File.Exists(paths.MediaPath))
                {
                    return false;
                }

                var raw = File.ReadAllBytes(paths.ManifestPath);
                var parsed = JsonSerializer.Deserialize<ArchiveManifest>(raw, JsonOptions);

                if (parsed is null
                    || parsed.Version != 1
                    || parsed.RecordingId != recordingId
                    || parsed.StreamId != streamId
                    || parsed.Chunks is null
                    || parsed.Chunks.Length == 0)
                {
                    return false;
                }

                if (!TryValidateChunks(parsed.Chunks, out var total))
                {
                    return false;
                }

                var length = new FileInfo(paths.MediaPath).Length;

                if (total <= 0 || length < total)
                {
                    return false;
                }

                manifest = parsed;
                totalBytes = total;
                return true;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException
                or JsonException
                or ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        /// Validates the ordered chunk list: positive durations, monotonic non-overlapping time
        /// and contiguous byte ranges from zero.
        /// </summary>
        /// <param name="chunks">Chunks to validate.</param>
        /// <param name="totalBytes">Committed byte total when valid.</param>
        public static bool TryValidateChunks(
            IReadOnlyList<ArchiveChunk> chunks,
            out long totalBytes)
        {
            totalBytes = 0;

            if (chunks.Count == 0)
            {
                return false;
            }

            long expectedOffset = 0;
            DateTimeOffset? previousEnd = null;

            foreach (var chunk in chunks)
            {
                if (chunk.End <= chunk.Start
                    || chunk.ByteLength <= 0
                    || chunk.ByteOffset != expectedOffset)
                {
                    return false;
                }

                if (previousEnd is { } end && chunk.Start < end)
                {
                    return false;
                }

                long next;

                try
                {
                    next = checked(expectedOffset + chunk.ByteLength);
                }
                catch (OverflowException)
                {
                    return false;
                }

                expectedOffset = next;
                previousEnd = chunk.End;
            }

            totalBytes = expectedOffset;
            return totalBytes > 0;
        }

        /// <summary>
        /// Truncates one recording media file to its last committed manifest byte total.
        /// </summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="recordingId">Recording identifier.</param>
        /// <param name="totalBytes">Committed byte total to keep.</param>
        public bool TruncateRecording(Guid streamId, Guid recordingId, long totalBytes)
        {
            if (!TryResolveRecordingPaths(streamId, recordingId, out var paths) || paths is null)
            {
                return false;
            }

            try
            {
                if (!File.Exists(paths.MediaPath))
                {
                    return false;
                }

                using var stream = new FileStream(
                    paths.MediaPath,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete);

                if (stream.Length > totalBytes)
                {
                    stream.SetLength(totalBytes);
                    stream.Flush(true);
                }

                return true;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                return false;
            }
        }

        /// <summary>Truncates one recording media file to a known byte count if it is longer.</summary>
        /// <param name="mediaPath">Rooted media path already resolved by the caller.</param>
        /// <param name="totalBytes">Byte count to keep.</param>
        public static bool TruncateMediaFile(string mediaPath, long totalBytes)
        {
            try
            {
                if (!File.Exists(mediaPath))
                {
                    return false;
                }

                using var stream = new FileStream(
                    mediaPath,
                    FileMode.Open,
                    FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete);

                if (stream.Length > totalBytes)
                {
                    stream.SetLength(totalBytes);
                    stream.Flush(true);
                }

                return true;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                return false;
            }
        }

        /// <summary>Deletes a recording's media file and manifest best effort.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="recordingId">Recording identifier.</param>
        public void DeleteRecordingFiles(Guid streamId, Guid recordingId)
        {
            if (!TryResolveRecordingPaths(streamId, recordingId, out var paths) || paths is null)
            {
                return;
            }

            TryDeleteFile(paths.MediaPath);
            TryDeleteFile(paths.ManifestPath);
        }

        /// <summary>Deletes a recording's files when the identifiers are untrusted; best effort.</summary>
        /// <param name="streamId">Stream identifier.</param>
        /// <param name="recordingId">Recording identifier.</param>
        public void DeleteDerivedFiles(Guid streamId, Guid recordingId)
            => DeleteRecordingFiles(streamId, recordingId);

        /// <summary>Enumerates every per-stream recording directory under the archive streams root.</summary>
        public IReadOnlyList<(Guid StreamId, string RecordingsDirectory)> ListStreamRecordingDirectories()
        {
            var found = new List<(Guid, string)>();

            try
            {
                if (!Directory.Exists(StreamsRoot))
                {
                    return found;
                }

                foreach (var streamDirectory in Directory.EnumerateDirectories(StreamsRoot))
                {
                    var name = Path.GetFileName(streamDirectory);

                    if (!Guid.TryParseExact(name, "N", out var streamId))
                    {
                        continue;
                    }

                    var recordings = Path.Combine(streamDirectory, "recordings");

                    if (Directory.Exists(recordings))
                    {
                        found.Add((streamId, recordings));
                    }
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }

            return found;
        }

        /// <summary>
        /// Parses a recording file name into its recording identifier and whether it is the
        /// manifest sidecar.
        /// </summary>
        /// <param name="fileName">File name without directory.</param>
        /// <param name="recordingId">Parsed identifier when valid.</param>
        /// <param name="isManifest">True for <c>.ts.json</c> or its temp sibling; false for <c>.ts</c>.</param>
        public static bool TryParseRecordingFileName(
            string? fileName,
            out Guid recordingId,
            out bool isManifest)
            => TryParseRecordingFileName(fileName, out recordingId, out isManifest, out _);

        /// <summary>
        /// Parses a recording file name, including the atomic manifest temp sibling
        /// <c>{recordingId:N}.ts.json.tmp-{guid:N}</c> cleaned as orphan noise.
        /// </summary>
        /// <param name="fileName">File name without directory.</param>
        /// <param name="recordingId">Parsed identifier when valid.</param>
        /// <param name="isManifest">True for a manifest sidecar or its temp sibling.</param>
        /// <param name="isTemp">True for the atomic manifest temp file.</param>
        public static bool TryParseRecordingFileName(
            string? fileName,
            out Guid recordingId,
            out bool isManifest,
            out bool isTemp)
        {
            recordingId = Guid.Empty;
            isManifest = false;
            isTemp = false;

            if (string.IsNullOrEmpty(fileName))
            {
                return false;
            }

            var match = RecordingFilePattern.Match(fileName);

            if (match.Success
                && Guid.TryParseExact(match.Groups[1].Value, "N", out recordingId))
            {
                isManifest = match.Groups[2].Success;
                return true;
            }

            var tempMatch = TempManifestPattern.Match(fileName);

            if (tempMatch.Success
                && Guid.TryParseExact(tempMatch.Groups[1].Value, "N", out recordingId))
            {
                isManifest = true;
                isTemp = true;
                return true;
            }

            recordingId = Guid.Empty;
            return false;
        }

        /// <summary>Deletes one file best effort.</summary>
        /// <param name="path">Absolute file path.</param>
        public static void TryDeleteFile(string? path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }
        }

        private static void DeleteDirectoryQuietly(string directory)
        {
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
