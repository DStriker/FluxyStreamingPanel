namespace Fluxy.Core.Streaming.Utils
{
    /// <summary>
    /// Sanitizes the client's access query for HLS session/playlist URLs.
    /// </summary>
    /// <remarks>
    /// Only the two access query names the public guard understands are kept, and their values
    /// are re-encoded so a client-supplied query cannot break out of the sessionized playlist or
    /// segment URL. Everything else is dropped.
    /// </remarks>
    public static class RelayAccessQuery
    {
        private static readonly string[] AllowedKeys = ["play_token", "token"];

        /// <summary>
        /// Builds the normalized, URI-escaped access query fragment, or null when none is present.
        /// </summary>
        /// <param name="rawQuery">Raw query string with or without a leading question mark.</param>
        public static string? Sanitize(string? rawQuery)
        {
            if (string.IsNullOrWhiteSpace(rawQuery))
            {
                return null;
            }

            var text = rawQuery.Trim();

            if (text.StartsWith("?", StringComparison.Ordinal))
            {
                text = text[1..];
            }

            if (text.Length == 0 || text.IndexOfAny(['\r', '\n', '\0']) >= 0)
            {
                return null;
            }

            var parts = new List<string>();

            foreach (var pair in text.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var index = pair.IndexOf('=');
                var key = index < 0 ? pair : pair[..index];
                var value = index < 0 ? string.Empty : pair[(index + 1)..];

                if (!AllowedKeys.Contains(key, StringComparer.Ordinal))
                {
                    continue;
                }

                var decodedKey = Uri.UnescapeDataString(key);
                var decodedValue = Uri.UnescapeDataString(value.Replace("+", " ", StringComparison.Ordinal));

                if (!AllowedKeys.Contains(decodedKey, StringComparer.Ordinal))
                {
                    continue;
                }

                parts.Add($"{Uri.EscapeDataString(decodedKey)}={Uri.EscapeDataString(decodedValue)}");
            }

            return parts.Count == 0 ? null : string.Join("&", parts);
        }
    }
}
