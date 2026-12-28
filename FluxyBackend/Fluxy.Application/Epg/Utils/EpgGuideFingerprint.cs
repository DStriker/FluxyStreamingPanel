using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fluxy.Core.Epg.Rows;

namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// Computes the cache fingerprint of the selected guide inputs: the canonical SHA-256 hex of
    /// every selected mapping group, every selected source's last refresh moment and the panel
    /// service name.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The canonical form is built in ordinal order and length-prefixed: input row order does
    /// not matter, and no delimiter or control character in a name, logo or channel key can make
    /// two different inputs produce the same bytes. Per <c>(source id, channel key)</c> group it
    /// carries the distinct non-blank stream names and logos; per distinct selected source it
    /// carries the source's last refresh moment as UTC ticks or the literal <c>null</c>; and
    /// alongside them it unconditionally carries the panel service name as its own tagged,
    /// length-prefixed value (including the default or fallback name).
    /// </para>
    /// <para>
    /// The result is the 64-character lower-case hex string the service puts under the
    /// <c>fluxy:epg:v2:guide:</c> key prefix. A successful refresh moves the source's timestamp, a
    /// mapping or display-name or logo edit changes a group and a panel service-name change adds
    /// a different value, so each invalidates the cache immediately in the same process; other
    /// processes observe the settings snapshot within its TTL. The v2 prefix keeps old v1 cached
    /// XML (which used raw-key channel ids) unreachable until its TTL expires.
    /// </para>
    /// </remarks>
    public static class EpgGuideFingerprint
    {
        /// <summary>Length of the lower-case hex digest.</summary>
        public const int HexLength = 64;

        /// <summary>
        /// Computes the fingerprint of the selected channel rows and panel service name.
        /// </summary>
        /// <param name="channelRows">One row per configured video stream.</param>
        /// <param name="serviceName">
        /// Panel service name read from the settings snapshot for this request; appended
        /// unconditionally, including the default or fallback value.
        /// </param>
        public static string Compute(
            IReadOnlyList<EpgGuideChannelRow> channelRows,
            string? serviceName)
        {
            var builder = new StringBuilder();

            AppendTag(builder, "groups");

            var groups = channelRows
                .GroupBy(row => (row.SourceId, row.ChannelKey))
                .Select(group => new
                {
                    group.Key.SourceId,
                    group.Key.ChannelKey,
                    Names = group
                        .Select(row => row.StreamName)
                        .Where(name => !string.IsNullOrWhiteSpace(name))
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(name => name, StringComparer.Ordinal)
                        .ToList(),
                    Logos = group
                        .Select(row => row.LogoUrl)
                        .Where(logo => !string.IsNullOrWhiteSpace(logo))
                        .Select(logo => logo!)
                        .Distinct(StringComparer.Ordinal)
                        .OrderBy(logo => logo, StringComparer.Ordinal)
                        .ToList()
                })
                .OrderBy(group => SourceIdText(group.SourceId), StringComparer.Ordinal)
                .ThenBy(group => group.ChannelKey, StringComparer.Ordinal)
                .ToList();

            AppendCount(builder, groups.Count);

            foreach (var group in groups)
            {
                AppendString(builder, SourceIdText(group.SourceId));
                AppendString(builder, group.ChannelKey);
                AppendStringList(builder, group.Names);
                AppendStringList(builder, group.Logos);
            }

            AppendTag(builder, "sources");

            var sources = channelRows
                .GroupBy(row => row.SourceId)
                .OrderBy(group => SourceIdText(group.Key), StringComparer.Ordinal)
                .ToList();

            AppendCount(builder, sources.Count);

            foreach (var source in sources)
            {
                AppendString(builder, SourceIdText(source.Key));

                var timestamps = source
                    .Select(row => row.SourceLastEpgUpdatedAt)
                    .Distinct()
                    .OrderBy(value => value is null ? 0 : 1)
                    .ThenBy(value => value ?? default)
                    .ToList();

                AppendCount(builder, timestamps.Count);

                foreach (var timestamp in timestamps)
                {
                    if (timestamp is null)
                    {
                        builder.Append("null;");
                    }
                    else
                    {
                        builder.Append("ts;")
                            .Append(timestamp.Value.UtcDateTime.Ticks.ToString(CultureInfo.InvariantCulture))
                            .Append(';');
                    }
                }
            }

            AppendTag(builder, "serviceName");
            AppendString(builder, serviceName);

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));

            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string SourceIdText(Guid sourceId) => sourceId.ToString("D");

        private static void AppendTag(StringBuilder builder, string tag)
        {
            builder.Append(tag).Append(';');
        }

        private static void AppendCount(StringBuilder builder, int count)
        {
            builder.Append(count.ToString(CultureInfo.InvariantCulture)).Append(';');
        }

        private static void AppendString(StringBuilder builder, string? value)
        {
            if (value is null)
            {
                builder.Append("null;");
                return;
            }

            builder.Append(value.Length.ToString(CultureInfo.InvariantCulture))
                .Append(':')
                .Append(value)
                .Append(';');
        }

        private static void AppendStringList(StringBuilder builder, IReadOnlyList<string> values)
        {
            AppendCount(builder, values.Count);

            foreach (var value in values)
            {
                AppendString(builder, value);
            }
        }
    }
}
