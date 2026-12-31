using System.Globalization;

namespace Fluxy.Core.Archive.Utils
{
    /// <summary>
    /// Bounds and fixed wire values of the public timeshift archive endpoint.
    /// </summary>
    public static class TimeshiftLimits
    {
        /// <summary>Longest requested window in minutes (7 days).</summary>
        public const int MaxDurationMinutes = 10080;

        /// <summary>The one media type timeshift serves.</summary>
        public const string ContentType = "video/mp2t";

        /// <summary>The generic description recorded when a timeshift request is refused.</summary>
        public const string FailureDescription = "The requested archive is not available.";

        /// <summary>
        /// Parses a strict ASCII decimal duration segment in the inclusive range
        /// <c>1..MaxDurationMinutes</c>. Signs, whitespace and non-digits are refused.
        /// </summary>
        /// <param name="raw">Raw route segment.</param>
        /// <param name="minutes">Parsed duration when valid.</param>
        public static bool TryParseDurationMinutes(string? raw, out int minutes)
        {
            minutes = 0;

            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }

            foreach (var character in raw)
            {
                if (character is < '0' or > '9')
                {
                    return false;
                }
            }

            if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
            {
                return false;
            }

            if (parsed < 1 || parsed > MaxDurationMinutes)
            {
                return false;
            }

            minutes = parsed;
            return true;
        }
    }
}
