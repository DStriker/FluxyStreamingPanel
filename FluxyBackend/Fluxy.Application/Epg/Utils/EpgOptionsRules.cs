using System.Globalization;
using Fluxy.Core.Epg.Options;
using Microsoft.Extensions.Options;

namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// The rules the <c>Epg</c> configuration section has to pass before the host starts.
    /// </summary>
    /// <remarks>
    /// Every message names the setting it is about, <c>Epg:&lt;Property&gt;</c>, because the
    /// section is checked while the host starts and the operator has only the exception text to
    /// find which value to fix. The rules apply regardless of <c>Epg:Enabled</c>: a disabled
    /// section that holds a nonsensical limit would start failing the moment somebody switched
    /// it on, far from the edit that broke it.
    /// </remarks>
    public sealed class EpgOptionsRules : IValidateOptions<EpgOptions>
    {
        /// <summary>Prefix every validation message starts with.</summary>
        public const string SettingPrefix = EpgOptions.SectionName;

        /// <inheritdoc />
        ValidateOptionsResult IValidateOptions<EpgOptions>.Validate(
            string? name,
            EpgOptions options)
        {
            var errors = Validate(options);

            return errors.Count == 0
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail(errors);
        }

        /// <summary>
        /// Validates one bound <c>Epg</c> section and returns every message, each naming its
        /// setting. An empty list means the section is valid.
        /// </summary>
        /// <param name="options">Values bound from the section.</param>
        /// <returns>Failure messages; empty when the options are valid.</returns>
        public static IReadOnlyList<string> Validate(EpgOptions options)
        {
            var errors = new List<string>();

            if (options.TickSeconds < 1)
            {
                errors.Add($"{Setting(nameof(EpgOptions.TickSeconds))} must be at least 1.");
            }

            if (options.RequestTimeoutSeconds < 1)
            {
                errors.Add($"{Setting(nameof(EpgOptions.RequestTimeoutSeconds))} must be at least 1.");
            }

            if (options.MaxDownloadBytes < 1)
            {
                errors.Add($"{Setting(nameof(EpgOptions.MaxDownloadBytes))} must be at least 1 byte.");
            }

            if (options.MaxDecompressedBytes < 1)
            {
                errors.Add($"{Setting(nameof(EpgOptions.MaxDecompressedBytes))} must be at least 1 byte.");
            }

            if (options.MaxProgrammesPerSource < 1)
            {
                errors.Add($"{Setting(nameof(EpgOptions.MaxProgrammesPerSource))} must be at least 1.");
            }

            if (options.GuideCacheTtlSeconds < 1)
            {
                errors.Add($"{Setting(nameof(EpgOptions.GuideCacheTtlSeconds))} must be at least 1 second.");
            }

            if (!TryResolveTimeZone(options.TimeZone, out _))
            {
                errors.Add(
                    $"{Setting(nameof(EpgOptions.TimeZone))} must be a time zone identifier this " +
                    "system can resolve (for example 'UTC' or 'Europe/Berlin').");
            }

            var hasRefreshTime = !string.IsNullOrWhiteSpace(options.RefreshTime);
            if (hasRefreshTime && !TryParseRefreshTime(options.RefreshTime, out _))
            {
                errors.Add(
                    $"{Setting(nameof(EpgOptions.RefreshTime))} must be a 24-hour time in HH:mm " +
                    "format from 00:00 to 23:59.");
            }

            var hasRefreshInterval = options.RefreshInterval is not null;
            if (options.RefreshInterval is { } interval && interval <= TimeSpan.Zero)
            {
                errors.Add($"{Setting(nameof(EpgOptions.RefreshInterval))} must be greater than zero.");
            }

            if (hasRefreshTime && hasRefreshInterval)
            {
                errors.Add(
                    $"{Setting(nameof(EpgOptions.RefreshTime))} and " +
                    $"{Setting(nameof(EpgOptions.RefreshInterval))} cannot both be configured; " +
                    "configure only one refresh mode.");
            }

            if (options.Enabled && !hasRefreshTime && !hasRefreshInterval)
            {
                errors.Add(
                    $"{Setting(nameof(EpgOptions.Enabled))} is true, so either " +
                    $"{Setting(nameof(EpgOptions.RefreshTime))} or " +
                    $"{Setting(nameof(EpgOptions.RefreshInterval))} must be configured.");
            }

            return errors;
        }

        /// <summary>
        /// Parses the configured daily refresh time, treating null or whitespace as omitted.
        /// </summary>
        /// <param name="value">Configured value, possibly null or whitespace.</param>
        /// <param name="time">Parsed time when the method returns true.</param>
        /// <returns>
        /// True when the value is a valid <c>HH:mm</c> time from 00:00 to 23:59. A null or
        /// whitespace value returns false; the caller treats that as "daily mode not configured".
        /// </returns>
        public static bool TryParseRefreshTime(string? value, out TimeOnly time)
        {
            time = default;

            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var trimmed = value.Trim();
            if (trimmed.Length != 5 || trimmed[2] != ':')
            {
                return false;
            }

            if (!int.TryParse(trimmed.AsSpan(0, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var hour)
                || !int.TryParse(trimmed.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var minute)
                || hour > 23
                || minute > 59)
            {
                return false;
            }

            time = new TimeOnly(hour, minute);
            return true;
        }

        /// <summary>
        /// Resolves a configured time zone identifier.
        /// </summary>
        /// <param name="value">Configured identifier, possibly null or blank.</param>
        /// <param name="zone">Resolved zone when the method returns true.</param>
        /// <returns>True when the identifier names a zone this system can resolve.</returns>
        public static bool TryResolveTimeZone(string? value, out TimeZoneInfo zone)
        {
            zone = TimeZoneInfo.Utc;

            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            try
            {
                zone = TimeZoneInfo.FindSystemTimeZoneById(value.Trim());
                return true;
            }
            catch (TimeZoneNotFoundException)
            {
                return false;
            }
            catch (InvalidTimeZoneException)
            {
                return false;
            }
        }

        /// <summary>Qualifies one property name as its configuration key.</summary>
        private static string Setting(string property) => $"{SettingPrefix}:{property}";
    }
}
