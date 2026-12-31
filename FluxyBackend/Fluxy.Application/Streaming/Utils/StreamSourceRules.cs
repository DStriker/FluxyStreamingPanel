using System.Net;

namespace Fluxy.Application.Streaming.Utils
{
    /// <summary>
    /// Validation and escaping rules for admin-configured ffmpeg source strings and playlist
    /// entries.
    /// </summary>
    /// <remarks>
    /// Every source string is admin-configured but still untrusted input to the argument
    /// builder: no CR/LF/NUL may reach an argument or a concat list, stream URLs use a fixed
    /// scheme allowlist (with IP-literal host and explicit port for udp/rtp), playlist entries
    /// are an HTTP/HTTPS URL or a readable local file, and concat lines are single-quote
    /// escaped. Client requests never supply any of these values.
    /// </remarks>
    public static class StreamSourceRules
    {
        private static readonly HashSet<string> AllowedSchemes = new(StringComparer.OrdinalIgnoreCase)
        {
            "http", "https", "rtsp", "rtsps", "rtmp", "rtmps", "udp", "rtp", "srt"
        };

        /// <summary>Whether a string contains no CR, LF or NUL.</summary>
        /// <param name="value">Value to inspect.</param>
        public static bool IsSafeText(string? value)
            => value is not null && value.IndexOfAny(['\r', '\n', '\0']) < 0;

        /// <summary>
        /// Validates a Permanent source URL against the scheme allowlist and host/port rules.
        /// </summary>
        /// <param name="value">Admin-configured source string.</param>
        /// <param name="normalized">Trimmed source to pass as one ffmpeg argument.</param>
        public static bool TryNormalizeStreamUrl(string? value, out string normalized)
        {
            normalized = string.Empty;

            if (string.IsNullOrWhiteSpace(value) || !IsSafeText(value))
            {
                return false;
            }

            var trimmed = value.Trim();

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                || !AllowedSchemes.Contains(uri.Scheme))
            {
                return false;
            }

            if (string.Equals(uri.Scheme, "udp", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Scheme, "rtp", StringComparison.OrdinalIgnoreCase))
            {
                if (!IPAddress.TryParse(uri.Host, out _) || uri.Port <= 0)
                {
                    return false;
                }
            }
            else if (string.IsNullOrWhiteSpace(uri.Host))
            {
                return false;
            }

            normalized = trimmed;
            return true;
        }

        /// <summary>Validates an absolute HTTP/HTTPS URL with a syntactically valid host.</summary>
        /// <param name="value">Configured URL.</param>
        /// <param name="normalized">Trimmed URL.</param>
        public static bool TryNormalizeHttpUrl(string? value, out string normalized)
        {
            normalized = string.Empty;

            if (string.IsNullOrWhiteSpace(value) || !IsSafeText(value))
            {
                return false;
            }

            var trimmed = value.Trim();

            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
                || string.IsNullOrWhiteSpace(uri.Host))
            {
                return false;
            }

            normalized = trimmed;
            return true;
        }

        /// <summary>
        /// Validates/normalizes one playlist entry: an HTTP/HTTPS URL or a local path, resolved
        /// against the content root and required to be a readable file.
        /// </summary>
        /// <param name="value">Configured playlist entry.</param>
        /// <param name="contentRoot">API content root local paths are resolved against.</param>
        /// <param name="normalized">HTTP/HTTPS URL or canonical local file path.</param>
        public static bool TryNormalizePlaylistEntry(
            string? value,
            string contentRoot,
            out string normalized)
        {
            normalized = string.Empty;

            if (string.IsNullOrWhiteSpace(value) || !IsSafeText(value))
            {
                return false;
            }

            var trimmed = value.Trim();

            if (trimmed.Contains("://", StringComparison.Ordinal))
            {
                if (TryNormalizeHttpUrl(trimmed, out var url))
                {
                    normalized = url;
                    return true;
                }

                return false;
            }

            if (!TryResolveLocalPath(trimmed, contentRoot, out var path))
            {
                return false;
            }

            if (!IsReadableFile(path))
            {
                return false;
            }

            normalized = path;
            return true;
        }

        /// <summary>Resolves an absolute or content-root-relative local path without checking existence.</summary>
        /// <param name="value">Configured path.</param>
        /// <param name="contentRoot">Content root relative paths are rooted at.</param>
        /// <param name="path">Canonical full path.</param>
        public static bool TryResolveLocalPath(string? value, string contentRoot, out string path)
        {
            path = string.Empty;

            if (string.IsNullOrWhiteSpace(value) || !IsSafeText(value))
            {
                return false;
            }

            try
            {
                var trimmed = value.Trim();

                if (trimmed.Length == 0 || trimmed.IndexOfAny(Path.GetInvalidPathChars()) >= 0)
                {
                    return false;
                }

                var candidate = Path.IsPathRooted(trimmed)
                    ? trimmed
                    : Path.Combine(contentRoot, trimmed);

                path = Path.GetFullPath(candidate);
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

        /// <summary>Whether a path is an existing readable regular file.</summary>
        /// <param name="path">Full path to test.</param>
        public static bool IsReadableFile(string path)
        {
            try
            {
                var attributes = File.GetAttributes(path);

                if ((attributes & FileAttributes.Directory) != 0)
                {
                    return false;
                }

                using var stream = new FileStream(
                    path,
                    FileMode.Open,
                    FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);

                return true;
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or ArgumentException
                or NotSupportedException
                or PathTooLongException)
            {
                return false;
            }
        }

        /// <summary>Escapes one concat list entry for an ffmpeg <c>file</c> directive.</summary>
        /// <param name="entry">Already validated source/path.</param>
        public static string EscapeConcatEntry(string entry)
            => entry.Replace("'", "'\\''", StringComparison.Ordinal);

        /// <summary>Formats one ffmpeg concat list line.</summary>
        /// <param name="entry">Already validated/escaped entry.</param>
        public static string FormatConcatLine(string entry)
            => $"file '{entry}'";

        /// <summary>
        /// Projects restream header lines into the CRLF-joined value ffmpeg accepts, omitting
        /// lines that are not <c>Name: value</c>.
        /// </summary>
        /// <param name="rawHeaders">Operator-typed headers, one per line.</param>
        public static string? NormalizeRestreamHeaders(string? rawHeaders)
        {
            if (string.IsNullOrWhiteSpace(rawHeaders)
                || rawHeaders.IndexOf('\0') >= 0)
            {
                return null;
            }

            var lines = new List<string>();

            foreach (var raw in rawHeaders.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
            {
                var line = raw.Trim();

                if (line.Length == 0)
                {
                    continue;
                }

                var colon = line.IndexOf(':');

                if (colon <= 0 || string.IsNullOrWhiteSpace(line[..colon]))
                {
                    continue;
                }

                lines.Add(line);
            }

            return lines.Count == 0 ? null : string.Join("\r\n", lines);
        }

        /// <summary>Whether a Windows drive-relative or UNC path is local (informational helper).</summary>
        private static bool IsLocalPathCandidate(string trimmed)
            => Path.IsPathRooted(trimmed) || !trimmed.Contains("://", StringComparison.Ordinal);
    }
}
