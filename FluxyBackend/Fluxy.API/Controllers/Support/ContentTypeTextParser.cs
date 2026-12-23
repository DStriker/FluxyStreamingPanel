using Fluxy.Core.Content.Enums;

namespace Fluxy.API.Controllers.Support
{
    /// <summary>
    /// Turns the text of a content type field into the member it names, for the reseller
    /// content surface.
    /// </summary>
    /// <remarks>
    /// Matched member by member and compared after trimming and lowering, so
    /// <c>VideoStream</c> and <c>videostream</c> are the same request - the same semantics the
    /// admin categories and bouquet routes apply. The admin controllers keep their own private
    /// parser and are deliberately not refactored.
    /// </remarks>
    internal static class ContentTypeTextParser
    {
        /// <summary>Sentence a type that names no known member gets.</summary>
        public const string Hint =
            "The content type must be one of: videostream, audiostream, videoondemand, series.";

        /// <summary>Turns text into the kind of content it names, or null when it names none.</summary>
        /// <param name="value">Value from a query string.</param>
        public static ContentType? ParseOrNull(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "videostream" => ContentType.VideoStream,
                "audiostream" => ContentType.AudioStream,
                "videoondemand" => ContentType.VideoOnDemand,
                "series" => ContentType.Series,
                _ => null
            };
    }
}
