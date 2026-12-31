using System.Text.RegularExpressions;
using Fluxy.Core.Streaming.Enums;

namespace Fluxy.Application.Streaming.Utils
{
    /// <summary>
    /// Parses the first <c>ffmpeg -version</c> line and enforces the exact approved 9.1 token.
    /// </summary>
    public static class FfmpegVersionProbe
    {
        private static readonly Regex Accepted = new(
            @"^ffmpeg version 9\.1(?:$|[ .-])",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>Whether the first line names the exact supported FFmpeg 9.1 version.</summary>
        /// <param name="firstLine">First stdout/stderr line of the probe, or null.</param>
        public static bool IsAccepted(string? firstLine)
            => !string.IsNullOrEmpty(firstLine) && Accepted.IsMatch(firstLine.Trim());

        /// <summary>Extracts the version token from a version line.</summary>
        /// <param name="firstLine">First stdout/stderr line of the probe, or null.</param>
        public static string? ExtractDetectedVersion(string? firstLine)
        {
            if (string.IsNullOrWhiteSpace(firstLine))
            {
                return null;
            }

            var trimmed = firstLine.Trim();
            const string prefix = "ffmpeg version ";

            if (!trimmed.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var rest = trimmed[prefix.Length..].Trim();

            if (rest.Length == 0)
            {
                return null;
            }

            var end = rest.IndexOfAny([' ', '\t', '\r', '\n']);

            return end < 0 ? rest : rest[..end];
        }

        /// <summary>Classifies a first line into the probe outcome.</summary>
        /// <param name="firstLine">First stdout/stderr line, or null when none was read.</param>
        public static (FfmpegAvailabilityReason Reason, string? DetectedVersion) Classify(string? firstLine)
        {
            if (string.IsNullOrWhiteSpace(firstLine))
            {
                return (FfmpegAvailabilityReason.ProbeFailed, null);
            }

            var detected = ExtractDetectedVersion(firstLine);

            return IsAccepted(firstLine)
                ? (FfmpegAvailabilityReason.None, detected)
                : (FfmpegAvailabilityReason.VersionMismatch, detected);
        }
    }
}
