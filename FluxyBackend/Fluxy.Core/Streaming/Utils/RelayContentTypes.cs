namespace Fluxy.Core.Streaming.Utils
{
    /// <summary>
    /// The small media-extension map used for locally served VOD and episode files.
    /// </summary>
    public static class RelayContentTypes
    {
        private static readonly Dictionary<string, string> ByExtension = new(StringComparer.OrdinalIgnoreCase)
        {
            [".mp4"] = "video/mp4",
            [".m4v"] = "video/mp4",
            [".ts"] = "video/mp2t",
            [".webm"] = "video/webm",
            [".mkv"] = "video/x-matroska",
            [".avi"] = "video/x-msvideo",
            [".mov"] = "video/quicktime",
            [".mpeg"] = "video/mpeg",
            [".mpg"] = "video/mpeg",
            [".m3u8"] = "application/vnd.apple.mpegurl",
            [".m4s"] = "video/iso.segment",
            [".mp3"] = "audio/mpeg",
            [".aac"] = "audio/aac",
            [".ogg"] = "audio/ogg",
            [".flac"] = "audio/flac",
            [".wav"] = "audio/wav"
        };

        /// <summary>Resolves a file path's media type, or null when the extension is unknown.</summary>
        public static bool TryGetContentType(string path, out string contentType)
        {
            var extension = Path.GetExtension(path);

            if (!string.IsNullOrEmpty(extension)
                && ByExtension.TryGetValue(extension, out var known))
            {
                contentType = known;
                return true;
            }

            contentType = string.Empty;
            return false;
        }
    }
}
