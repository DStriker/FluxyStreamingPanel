using System.Globalization;
using System.Text.RegularExpressions;

namespace Fluxy.Core.Archive.Utils
{
    /// <summary>
    /// Strict ISO-8601 date-time parser for the timeshift <c>startDate</c> path segment.
    /// </summary>
    /// <remarks>
    /// Accepts exactly <c>yyyy-MM-ddTHH:mm:ss</c> with optional up to seven fractional digits,
    /// followed by <c>Z</c> or <c>±HH:mm</c>. Date-only values, missing offsets, spaces, extra
    /// text and invalid calendar values are refused. The framework already decodes the route
    /// segment once; a literal plus is never treated as a space in a path.
    /// </remarks>
    public static class TimeshiftDateParser
    {
        private static readonly Regex Pattern = new(
            @"^(\d{4})-(\d{2})-(\d{2})T(\d{2}):(\d{2}):(\d{2})(?:\.(\d{1,7}))?(Z|[+-]\d{2}:\d{2})$",
            RegexOptions.CultureInvariant | RegexOptions.Compiled);

        /// <summary>
        /// Parses one strict offset-aware date-time and normalizes it to UTC.
        /// </summary>
        /// <param name="raw">Decoded route segment.</param>
        /// <param name="instant">UTC instant when valid.</param>
        public static bool TryParse(string? raw, out DateTimeOffset instant)
        {
            instant = default;

            if (string.IsNullOrEmpty(raw))
            {
                return false;
            }

            var match = Pattern.Match(raw);

            if (!match.Success)
            {
                return false;
            }

            try
            {
                var year = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                var month = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
                var day = int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
                var hour = int.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
                var minute = int.Parse(match.Groups[5].Value, CultureInfo.InvariantCulture);
                var second = int.Parse(match.Groups[6].Value, CultureInfo.InvariantCulture);
                var fraction = match.Groups[7].Success
                    ? match.Groups[7].Value.PadRight(7, '0')
                    : "0000000";
                var ticks = int.Parse(fraction, CultureInfo.InvariantCulture);
                var offsetText = match.Groups[8].Value;

                TimeSpan offset;

                if (offsetText == "Z")
                {
                    offset = TimeSpan.Zero;
                }
                else
                {
                    var sign = offsetText[0] == '-' ? -1 : 1;
                    var offsetHours = int.Parse(
                        offsetText.AsSpan(1, 2),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture);
                    var offsetMinutes = int.Parse(
                        offsetText.AsSpan(4, 2),
                        NumberStyles.None,
                        CultureInfo.InvariantCulture);

                    if (offsetHours > 14 || offsetMinutes > 59 || (offsetHours == 14 && offsetMinutes > 0))
                    {
                        return false;
                    }

                    offset = new TimeSpan(0, sign * offsetHours, sign * offsetMinutes, 0);
                }

                var local = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified)
                    .AddTicks(ticks);
                var value = new DateTimeOffset(local, offset);

                instant = value.ToUniversalTime();
                return true;
            }
            catch (Exception exception) when (exception is ArgumentException or ArgumentOutOfRangeException)
            {
                return false;
            }
        }
    }
}
