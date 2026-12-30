using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Playlists.Models;
using Fluxy.Core.Playlists.Utils;

namespace Fluxy.Application.Playlists.Utils
{
    /// <summary>
    /// Computes the deterministic fingerprint of a built playlist document.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The canonical input is a sequence of tagged, length-prefixed values in final emission
    /// order: a version tag, the playlist identifier, the canonical slug, the requested stream
    /// type, the Enigma2 bouquet name and then, for every ordered entry, its kind, content
    /// identifier, display name, category, logo, EPG channel id, Enigma2 service reference,
    /// effective stream type, relative link path and season/episode numbers. Null values are
    /// marked distinctly from empty strings.
    /// </para>
    /// <para>
    /// Every value in the fingerprint affects the rendered output, so a visible name, order,
    /// category, logo, EPG pair or the configured bouquet name produces a new key immediately.
    /// Source-only or restream values are deliberately absent: a change that does not alter the
    /// output does not change the fingerprint.
    /// </para>
    /// </remarks>
    public static class PlaylistFingerprint
    {
        /// <summary>Length of the lower-case hex digest.</summary>
        public const int HexLength = 64;

        /// <summary>Computes the 64-character lower-case SHA-256 hex fingerprint of a document.</summary>
        /// <param name="document">Document built for the request.</param>
        public static string Compute(PlaylistDocument document)
        {
            var builder = new StringBuilder();

            AppendTag(builder, "version");
            AppendString(builder, "v1");
            AppendTag(builder, "playlistId");
            AppendString(builder, document.PlaylistId);
            AppendTag(builder, "slug");
            AppendString(builder, document.Slug);
            AppendTag(builder, "streamType");
            AppendString(builder, PlaylistStreamTypes.WireName(document.RequestedStreamType));
            AppendTag(builder, "enigma2BouquetName");
            AppendString(builder, document.Enigma2BouquetName);
            AppendTag(builder, "entries");
            AppendCount(builder, document.Entries.Count);

            foreach (var entry in document.Entries)
            {
                AppendTag(builder, "entry");
                AppendString(builder, KindWireName(entry.Kind));
                AppendString(builder, entry.ContentId.ToString("D"));
                AppendString(builder, entry.Name);
                AppendString(builder, entry.Category);
                AppendString(builder, entry.LogoUrl);
                AppendString(builder, entry.EpgChannelId);
                AppendString(builder, entry.Enigma2Sid);
                AppendString(
                    builder,
                    entry.StreamType is { } streamType
                        ? PlaylistStreamTypes.WireName(streamType)
                        : "none");
                AppendString(builder, entry.RelativeLinkPath);
                AppendNullableNumber(builder, entry.SeasonNumber);
                AppendNullableNumber(builder, entry.EpisodeNumber);
            }

            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));

            return Convert.ToHexString(hash).ToLowerInvariant();
        }

        private static string KindWireName(PlaylistEntryKind kind) => kind switch
        {
            PlaylistEntryKind.VideoStream => "video",
            PlaylistEntryKind.AudioStream => "audio",
            PlaylistEntryKind.Vod => "vod",
            PlaylistEntryKind.Episode => "episode",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown playlist entry kind.")
        };

        private static void AppendTag(StringBuilder builder, string tag)
            => builder.Append(tag).Append(':');

        private static void AppendCount(StringBuilder builder, int count)
            => builder.Append(count.ToString(CultureInfo.InvariantCulture)).Append(';');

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

        private static void AppendNullableNumber(StringBuilder builder, int? value)
        {
            if (value is null)
            {
                builder.Append("null;");
                return;
            }

            builder.Append(value.Value.ToString(CultureInfo.InvariantCulture)).Append(';');
        }
    }
}
