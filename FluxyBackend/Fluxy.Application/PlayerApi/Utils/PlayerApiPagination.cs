using System.Globalization;
using Fluxy.Core.PlayerApi.Utils;

namespace Fluxy.Application.PlayerApi.Utils
{
    /// <summary>
    /// Tolerant normalization of the optional <c>page</c> and <c>limit</c> query strings every
    /// paginated Player API list accepts.
    /// </summary>
    /// <remarks>
    /// Malformed input is normalized rather than refused: absent, empty or unparsable values fall
    /// back to the defaults, values below one fall back, and <c>limit</c> above the ceiling clamps
    /// to the ceiling. The caller echoes the normalized pair in the response page.
    /// </remarks>
    public static class PlayerApiPagination
    {
        /// <summary>Normalizes the two raw query values.</summary>
        /// <param name="page">Raw <c>page</c> value, or null.</param>
        /// <param name="limit">Raw <c>limit</c> value, or null.</param>
        /// <returns>One-based page and positive limit within the shared bounds.</returns>
        public static (int Page, int Limit) Parse(string? page, string? limit)
            => (
                ParsePositive(page, PlayerApiLimits.DefaultPage, max: null),
                ParsePositive(limit, PlayerApiLimits.DefaultLimit, PlayerApiLimits.MaxLimit));

        private static int ParsePositive(string? raw, int fallback, int? max)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return fallback;
            }

            if (!long.TryParse(
                raw.Trim(),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var value))
            {
                // A positive integer too large for long still counts as "above the ceiling"
                // rather than as unparsable: only non-numeric input falls back.
                var trimmed = raw.Trim();

                if (trimmed.Length > 0
                    && IsPositiveDigits(trimmed))
                {
                    return max ?? int.MaxValue;
                }

                return fallback;
            }

            if (value < 1)
            {
                return fallback;
            }

            if (max is { } ceiling && value > ceiling)
            {
                return ceiling;
            }

            return value > int.MaxValue ? int.MaxValue : (int)value;
        }

        private static bool IsPositiveDigits(string value)
        {
            var start = value[0] == '+' ? 1 : 0;

            if (start >= value.Length)
            {
                return false;
            }

            for (var index = start; index < value.Length; index++)
            {
                if (!char.IsAsciiDigit(value[index]))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
