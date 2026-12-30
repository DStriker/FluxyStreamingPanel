using Fluxy.Core.Playlists.Enums;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;

namespace Fluxy.Application.Playlists.Utils
{
    /// <summary>
    /// Evaluates the effective playlist capabilities of one subscription.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With a tariff plan attached the plan owns every effective value: the M3U family requires
    /// <c>Derived.SupportsPlaylist</c>, the Enigma2 family requires <c>Derived.SupportsEnigma2</c>,
    /// the stream types come from <c>Derived.OutputFormats</c> and the effective bouquets are
    /// <c>Derived.BouquetIds</c> (already ordered by bouquet position).
    /// </para>
    /// <para>
    /// Without a plan the subscription's own fields decide: the M3U family is available when the
    /// subscription carries a playlist id (the route that matched one guarantees it), the
    /// Enigma2 family only when it also carries an Enigma2 MAC, the stream types come from the
    /// stored <c>OutputFormats</c> and the bouquets are the subscription's own. <c>SupportsMag</c>
    /// alone enables neither family.
    /// </para>
    /// </remarks>
    public static class PlaylistCapability
    {
        /// <summary>
        /// Resolves the effective capability facts of one subscription.
        /// </summary>
        /// <param name="subscription">Subscription detail read for the request.</param>
        /// <returns>
        /// Effective M3U/Enigma2 flags, effective output formats and ordered effective bouquets.
        /// </returns>
        public static (
            bool SupportsM3u,
            bool SupportsEnigma2,
            SubscriptionOutputFormat OutputFormats,
            IReadOnlyList<Guid> BouquetIds) Effective(SubscriptionDetail subscription)
        {
            if (subscription.Derived is { } derived)
            {
                return (
                    derived.SupportsPlaylist,
                    derived.SupportsEnigma2,
                    derived.OutputFormats,
                    derived.BouquetIds);
            }

            return (
                !string.IsNullOrWhiteSpace(subscription.PlaylistId),
                !string.IsNullOrWhiteSpace(subscription.Enigma2Mac),
                subscription.OutputFormats,
                subscription.BouquetIds);
        }

        /// <summary>Whether the effective flags admit the requested capability family.</summary>
        /// <param name="supportsM3u">Effective M3U family flag.</param>
        /// <param name="supportsEnigma2">Effective Enigma2 family flag.</param>
        /// <param name="family">Format family the requested slug belongs to.</param>
        public static bool IsFamilyAllowed(
            bool supportsM3u,
            bool supportsEnigma2,
            PlaylistFormatFamily family) => family switch
            {
                PlaylistFormatFamily.M3u => supportsM3u,
                PlaylistFormatFamily.Enigma2 => supportsEnigma2,
                _ => false
            };

        /// <summary>Whether the effective output formats admit the requested stream type.</summary>
        /// <param name="formats">Effective output format flags.</param>
        /// <param name="streamType">Requested stream type.</param>
        public static bool IsStreamTypeAllowed(
            SubscriptionOutputFormat formats,
            PlaylistStreamType streamType) => streamType switch
            {
                PlaylistStreamType.Ts => formats.HasFlag(SubscriptionOutputFormat.MpegTs),
                PlaylistStreamType.Hls => formats.HasFlag(SubscriptionOutputFormat.Hls),
                _ => false
            };

        /// <summary>
        /// Whether the subscription's effective capabilities admit the requested format family
        /// and stream type.
        /// </summary>
        /// <param name="subscription">Subscription detail read for the request.</param>
        /// <param name="family">Format family the requested slug belongs to.</param>
        /// <param name="streamType">Requested stream type.</param>
        public static bool IsAllowed(
            SubscriptionDetail subscription,
            PlaylistFormatFamily family,
            PlaylistStreamType streamType)
        {
            var effective = Effective(subscription);

            return IsFamilyAllowed(effective.SupportsM3u, effective.SupportsEnigma2, family)
                && IsStreamTypeAllowed(effective.OutputFormats, streamType);
        }
    }
}
