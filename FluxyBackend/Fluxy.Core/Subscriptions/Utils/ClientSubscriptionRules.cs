using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;

namespace Fluxy.Core.Subscriptions.Utils
{
    /// <summary>
    /// The client cabinet's own rules about a subscription: which computed states count as
    /// usable and which services the row actually carries.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Usable is not the same as active.</b> A trial is not expired and its owner is not
    /// blocked, so it is usable exactly like an active subscription. The rule therefore accepts
    /// both <see cref="SubscriptionStatus.Active"/> and <see cref="SubscriptionStatus.Trial"/>
    /// and rejects <see cref="SubscriptionStatus.Blocked"/> and
    /// <see cref="SubscriptionStatus.Expired"/>. A null expiry never expires and can compose to
    /// either accepted state.
    /// </para>
    /// <para>
    /// The rule is written here rather than only as a database predicate so it can be pinned
    /// without a host, and the dashboard passes composed states through it as a second fence.
    /// </para>
    /// </remarks>
    public static class ClientSubscriptionRules
    {
        /// <summary>Wire name of the playlist service.</summary>
        public const string PlaylistService = "playlist";

        /// <summary>Wire name of the MAG service.</summary>
        public const string MagService = "mag";

        /// <summary>Wire name of the Enigma2 service.</summary>
        public const string Enigma2Service = "enigma2";

        /// <summary>The refusal when the subscription does not carry the service.</summary>
        public static readonly string[] IdentifierServiceAbsentRule =
        [
            "This subscription does not carry that service."
        ];

        /// <summary>The refusal when the subscription has no attached tariff plan.</summary>
        public static readonly string[] IdentifierPlanMissingRule =
        [
            "A service identifier can only be replaced while a tariff plan is attached."
        ];

        /// <summary>The refusal when the attached tariff plan does not support the service.</summary>
        public static readonly string[] IdentifierPlanNotSupportedRule =
        [
            "The attached tariff plan does not support that service."
        ];

        /// <summary>The refusal when a blank identifier would clear an existing service.</summary>
        public static readonly string[] IdentifierCannotClearRule =
        [
            "A service identifier cannot be cleared; enter a replacement value."
        ];

        /// <summary>The refusal for a body field outside the client update allowlist.</summary>
        public static readonly string[] ForbiddenPatchFieldRule =
        [
            "That field cannot be changed through the client subscription update."
        ];

        /// <summary>The refusal when one request both sets and clears the preferred server.</summary>
        public static readonly string[] PreferredServerContradictionRule =
        [
            "Send either a preferred server identifier or clearPreferredServer, not both."
        ];

        /// <summary>The refusal when a preferred-server identifier is not a uuid.</summary>
        public static readonly string[] IdentifierFormatRule =
        [
            "That value must be the identifier of the item it names, as a uuid."
        ];

        /// <summary>
        /// Every body field outside the client's update allowlist, in the camelCase spelling a
        /// JSON body carries.
        /// </summary>
        public static readonly IReadOnlyList<string> ForbiddenPatchFields =
        [
            "tariffPlanId",
            "clearTariffPlan",
            "tariffPlan",
            "plan",
            "expireAt",
            "maxConnections",
            "clearMaxConnections",
            "outputFormats",
            "bouquetIds",
            "isRestreamer",
            "isStbLock",
            "isCountryLock",
            "isTrial",
            "resellerId",
            "ownerId",
            "ownerUsername",
            "status",
            "createdAt",
            "updatedAt",
            "playToken",
            "derived",
            "credits",
            "userId",
            "username",
            "creatorId",
            "creatorUsername",
            "ownerBlocked",
            "tariffPlanName",
            "preferredServerName",
            "tariffPlanCost",
            "tariffPlanDurationValue",
            "tariffPlanDurationUnit",
            "bouquetNames",
            "services",
            "identifierEditing"
        ];

        /// <summary>The eight exact, case-sensitive top-level fields a client PATCH may carry.</summary>
        public static readonly IReadOnlyList<string> AllowedPatchFields =
        [
            "playlistId",
            "magMac",
            "enigma2Mac",
            "ipWhitelist",
            "userAgentWhitelist",
            "preferredServerId",
            "clearPreferredServer",
            "isIspLock"
        ];

        /// <summary>The sentence an exact duplicate JSON property gets.</summary>
        public static readonly string[] DuplicatePatchFieldRule =
        [
            "That field may only be sent once."
        ];

        /// <summary>The sentence a field whose JSON value is the wrong type gets.</summary>
        public static readonly string[] InvalidPatchFieldTypeRule =
        [
            "That field has an unsupported value type."
        ];

        /// <summary>The sentence a non-object update body gets.</summary>
        public static readonly string[] BodyMustBeObjectRule =
        [
            "The request body must be a JSON object."
        ];

        /// <summary>
        /// Canonical camelCase names of every known allowed and forbidden field, matched without
        /// regard to the case the body spelled them with.
        /// </summary>
        private static readonly IReadOnlyDictionary<string, string> KnownPatchFields =
            AllowedPatchFields
                .Concat(ForbiddenPatchFields)
                .Distinct(StringComparer.Ordinal)
                .ToDictionary(name => name, name => name, StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Whether a subscription in the given computed state counts as usable for the client
        /// dashboard.
        /// </summary>
        /// <param name="status">Computed state the subscription is in.</param>
        /// <returns>True for active and trial, false for blocked and expired.</returns>
        public static bool IsUsable(SubscriptionStatus status)
            => status is SubscriptionStatus.Active or SubscriptionStatus.Trial;

        /// <summary>
        /// The services the subscription actually carries, in a stable order.
        /// </summary>
        /// <param name="playlistId">Playlist identifier, or null when none is attached.</param>
        /// <param name="magMac">MAG MAC, or null when none is attached.</param>
        /// <param name="enigma2Mac">Enigma2 MAC, or null when none is attached.</param>
        /// <returns>Only the services with a present identifier.</returns>
        public static IReadOnlyList<string> PresentServices(
            string? playlistId,
            string? magMac,
            string? enigma2Mac)
        {
            var services = new List<string>(3);

            if (!string.IsNullOrWhiteSpace(playlistId))
            {
                services.Add(PlaylistService);
            }

            if (!string.IsNullOrWhiteSpace(magMac))
            {
                services.Add(MagService);
            }

            if (!string.IsNullOrWhiteSpace(enigma2Mac))
            {
                services.Add(Enigma2Service);
            }

            return services;
        }

        /// <summary>
        /// Whether one present service identifier may be replaced, and why not when it may not.
        /// </summary>
        /// <param name="servicePresent">Whether the subscription currently carries the service.</param>
        /// <param name="planPresent">Whether a tariff plan is attached and resolved.</param>
        /// <param name="planSupportsService">Whether the attached plan supports the service.</param>
        public static ClientIdentifierEditCapability IdentifierCapability(
            bool servicePresent,
            bool planPresent,
            bool planSupportsService)
        {
            if (!servicePresent)
            {
                return new ClientIdentifierEditCapability
                {
                    Editable = false,
                    Reason = ClientIdentifierEditReason.ServiceAbsent
                };
            }

            if (!planPresent)
            {
                return new ClientIdentifierEditCapability
                {
                    Editable = false,
                    Reason = ClientIdentifierEditReason.PlanMissing
                };
            }

            if (!planSupportsService)
            {
                return new ClientIdentifierEditCapability
                {
                    Editable = false,
                    Reason = ClientIdentifierEditReason.PlanNotSupported
                };
            }

            return new ClientIdentifierEditCapability
            {
                Editable = true,
                Reason = ClientIdentifierEditReason.Editable
            };
        }

        /// <summary>
        /// The identifier-editing capability for all three services of one subscription.
        /// </summary>
        public static ClientIdentifierEditing IdentifierEditing(
            string? playlistId,
            string? magMac,
            string? enigma2Mac,
            bool planPresent,
            bool supportsPlaylist,
            bool supportsMag,
            bool supportsEnigma2)
            => new()
            {
                Playlist = IdentifierCapability(
                    !string.IsNullOrWhiteSpace(playlistId),
                    planPresent,
                    supportsPlaylist),
                Mag = IdentifierCapability(
                    !string.IsNullOrWhiteSpace(magMac),
                    planPresent,
                    supportsMag),
                Enigma2 = IdentifierCapability(
                    !string.IsNullOrWhiteSpace(enigma2Mac),
                    planPresent,
                    supportsEnigma2)
            };

        /// <summary>
        /// Classifies what a body sent for one identifier: keep, refused blank, or replace.
        /// </summary>
        public static ClientIdentifierPatchKind IdentifierPatchKindOf(string? value)
        {
            if (value is null)
            {
                return ClientIdentifierPatchKind.Keep;
            }

            return string.IsNullOrWhiteSpace(value)
                ? ClientIdentifierPatchKind.RefuseEmpty
                : ClientIdentifierPatchKind.Replace;
        }

        /// <summary>
        /// The allowlist value after a patch: absent keeps the stored list, an empty list clears,
        /// and a non-empty list replaces wholesale.
        /// </summary>
        public static IReadOnlyList<string> ResolveAllowlist(
            IReadOnlyList<string> current,
            IReadOnlyList<string>? patch)
            => patch ?? current;

        /// <summary>Whether a camelCase body field is outside the client update allowlist.</summary>
        public static bool IsForbiddenPatchField(string field)
            => ForbiddenPatchFields.Contains(field, StringComparer.Ordinal);

        /// <summary>
        /// Whether a raw top-level JSON property name is one of the eight exact, case-sensitive
        /// fields the client PATCH accepts.
        /// </summary>
        public static bool IsAllowedPatchField(string field)
            => AllowedPatchFields.Contains(field, StringComparer.Ordinal);

        /// <summary>
        /// Canonical camelCase error key for a raw JSON property name. Known fields match without
        /// regard to case (so <c>PLAYLISTID</c> and <c>PlaylistId</c> both map to
        /// <c>playlistId</c>); an unknown field gets its first character lower-cased so
        /// <c>foo</c> and <c>Foo</c> collide under one key.
        /// </summary>
        public static string CanonicalPatchFieldName(string field)
        {
            if (KnownPatchFields.TryGetValue(field, out var known))
            {
                return known;
            }

            return field.Length == 0
                ? field
                : char.ToLowerInvariant(field[0]) + field[1..];
        }

        /// <summary>
        /// Errors for the body fields outside the allowlist, keyed by the canonical camelCase name
        /// the transport reports. Case variants collapse to one entry, so two spellings of one
        /// forbidden field never make the error map contain duplicate normalized keys.
        /// </summary>
        public static Dictionary<string, string[]> RefusedPatchFields(IEnumerable<string> sentFields)
        {
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            foreach (var field in sentFields)
            {
                var canonical = CanonicalPatchFieldName(field);

                if (!errors.ContainsKey(canonical))
                {
                    errors[canonical] = ForbiddenPatchFieldRule;
                }
            }

            return errors;
        }
    }
}
