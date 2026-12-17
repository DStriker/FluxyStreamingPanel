using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Models;

namespace Fluxy.Application.Subscriptions.Utils
{
    /// <summary>
    /// The rules only the reseller surface has: who may be an owner, which plan a create may
    /// name, which fields a reseller patch may carry, and which bulk operations it may run.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The reseller surface reuses <see cref="SubscriptionRules"/> for everything the admin
    /// surface also asks - plan availability, expiry arithmetic, the service-support clear and the
    /// minimum-one-service refusal - because those are facts about a subscription rather than
    /// about who is editing it. What is left here is the difference: the owner resolution, the
    /// mandatory plan, the patch allowlist and the bulk allowlist.
    /// </para>
    /// <para>
    /// The keys of the maps are the C# names of the fields on the commands and requests, the
    /// convention every other service here follows; the transport turns them into the camelCase
    /// names a form reads. The two exceptions are the patch refusal keys and the bulk action
    /// refusal, which are stated in the camelCase a body actually carries - those come from a
    /// body, not from a property of this layer.
    /// </para>
    /// </remarks>
    public static class ResellerSubscriptionRules
    {
        /// <summary>The sentence an owner name that does not resolve gets.</summary>
        public static readonly string[] OwnerNotFoundRule =
        [
            "There is no client with that username. A reseller may issue to itself or to a client."
        ];

        /// <summary>The sentence a create with no plan gets.</summary>
        public static readonly string[] PlanRequiredRule =
        [
            "A subscription must be issued under a tariff plan."
        ];

        /// <summary>The sentence a patch field that only the plan may own gets.</summary>
        public static readonly string[] ForbiddenFieldRule =
        [
            "That field is set by the subscription's tariff plan and cannot be changed here."
        ];

        /// <summary>The sentence an owner change on an edit gets.</summary>
        public static readonly string[] OwnerImmutableRule =
        [
            "The owner of a subscription cannot be changed after it is issued."
        ];

        /// <summary>The sentence a bulk body that names one of the admin-only operations gets.</summary>
        public static readonly string[] BulkActionRefusedRule =
        [
            "A reseller may run only: prolong, change-server, clear-server, delete-playlist, " +
                "delete-mag and delete-enigma2."
        ];

        /// <summary>The sentence a bulk body that names no operation gets.</summary>
        public static readonly string[] BulkActionUnknownRule =
        [
            "The action must be one of: prolong, change-server, clear-server, delete-playlist, " +
                "delete-mag, delete-enigma2."
        ];

        /// <summary>The sentence a bulk body with no identifiers gets.</summary>
        public static readonly string[] BulkIdsRequiredRule =
        [
            "Select at least one subscription."
        ];

        /// <summary>The sentence a bulk body naming more identifiers than one page holds gets.</summary>
        public static readonly string[] BulkIdsTooManyRule =
        [
            "At most " + Core.Subscriptions.Utils.SubscriptionBulkLimits.MaxItems +
                " subscriptions may be named in one request."
        ];

        /// <summary>The sentence a bulk server change with no server gets.</summary>
        public static readonly string[] BulkServerRequiredRule =
        [
            "A bulk server change needs the server to attach."
        ];

        /// <summary>
        /// The patch fields a reseller may not set, in the camelCase spelling a body carries.
        /// </summary>
        /// <remarks>
        /// Every one of them is plan-owned or the owner itself. The transport declares each as a
        /// nullable member so a *sent* value can be refused by name; a field the contract did not
        /// declare would be silently dropped by model binding, and the spec requires the named
        /// refusal.
        /// </remarks>
        public static readonly IReadOnlyList<string> ForbiddenPatchFields =
        [
            "tariffPlanId",
            "clearTariffPlan",
            "expireAt",
            "maxConnections",
            "clearMaxConnections",
            "outputFormats",
            "bouquetIds",
            "isRestreamer",
            "isStbLock",
            "isCountryLock",
            "isTrial",
            "isIspLock",
            "resellerId",
            "ownerId",
            "ownerUsername"
        ];

        /// <summary>
        /// The patch fields that would reassign the owner, which get their own refusal.
        /// </summary>
        public static readonly IReadOnlyList<string> OwnerFields = ["ownerId", "ownerUsername"];

        /// <summary>Whether an account may be the owner of a subscription the reseller issues.</summary>
        /// <param name="resellerId">Issuer - the token's subject.</param>
        /// <param name="accountId">Account being considered.</param>
        /// <param name="role">Level that account holds.</param>
        /// <remarks>
        /// The rule is the role, not a relation: any <c>Client</c>-role account may be sold to,
        /// and the reseller itself is the second legitimate owner. An <c>Admin</c>, another
        /// reseller and an unknown account are all refused identically.
        /// </remarks>
        public static bool CanBeOwnedBy(Guid resellerId, Guid accountId, UserRole role)
            => accountId == resellerId || role == UserRole.Client;

        /// <summary>
        /// Resolves an account as a possible owner, answering a miss with an empty resolution.
        /// </summary>
        /// <param name="resellerId">Issuer - the token's subject.</param>
        /// <param name="account">Account the username named, or null when none does.</param>
        public static OwnerResolution ResolveOwner(Guid resellerId, User? account)
        {
            if (account is null
                || !CanBeOwnedBy(resellerId, account.Id, account.Role))
            {
                return new OwnerResolution { Found = false };
            }

            return new OwnerResolution
            {
                Found = true,
                Id = account.Id,
                Username = account.Username,
                Role = account.Role
            };
        }

        /// <summary>
        /// Whether a plan may be attached to a subscription whose owner belongs to the group.
        /// </summary>
        /// <param name="plan">The plan, with the groups it may be sold to.</param>
        /// <param name="ownerGroupId">Group the owner belongs to.</param>
        /// <remarks>
        /// Reuses <see cref="SubscriptionRules.IsAvailableToOwner"/> rather than restating the
        /// predicate, so the create's refusal and the plans read answer the same question the same
        /// way.
        /// </remarks>
        public static bool IsPlanAvailable(SubscriptionPlanContext plan, Guid ownerGroupId)
            => SubscriptionRules.IsAvailableToOwner(plan, ownerGroupId);

        /// <summary>
        /// The errors a patch that names a field outside the allowlist is refused with.
        /// </summary>
        /// <param name="sentFields">Fields the body actually carried, in the camelCase spelling.</param>
        /// <returns>
        /// One entry per refused field, empty when every field the body named is allowed. The
        /// owner fields get their own sentence; everything else is the plan-owned refusal.
        /// </returns>
        public static Dictionary<string, string[]> RefusedPatchFields(IEnumerable<string> sentFields)
        {
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            foreach (var field in sentFields)
            {
                if (OwnerFields.Contains(field, StringComparer.Ordinal))
                {
                    errors[field] = OwnerImmutableRule;
                }
                else if (ForbiddenPatchFields.Contains(field, StringComparer.Ordinal))
                {
                    errors[field] = ForbiddenFieldRule;
                }
            }

            return errors;
        }

        /// <summary>
        /// Resolves a bulk body's action and identifiers, refusing anything a reseller may not run.
        /// </summary>
        /// <param name="action">The operation as the body spelled it.</param>
        /// <param name="ids">Identifiers the body named, already parsed and deduplicated.</param>
        /// <returns>
        /// The resolved action (null when it did not resolve) and the body errors; the action is
        /// non-null exactly when the errors are empty.
        /// </returns>
        /// <remarks>
        /// The four admin-only operations are refused by name rather than falling through to
        /// "unknown", because a client that sent one asked for a real operation it may not run -
        /// the answer must say so, not pretend the word was a typo.
        /// </remarks>
        public static (ResellerBulkAction? Action, Dictionary<string, string[]> Errors) ValidateBulkBody(
            string? action,
            IReadOnlyList<Guid> ids)
        {
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
            var parsed = ParseBulkAction(action);

            if (parsed is null)
            {
                errors["Action"] = action is not null && IsKnownAdminOnlyAction(action)
                    ? BulkActionRefusedRule
                    : BulkActionUnknownRule;
            }

            if (ids.Count is 0)
            {
                errors["Ids"] = BulkIdsRequiredRule;
            }
            else if (ids.Count > Core.Subscriptions.Utils.SubscriptionBulkLimits.MaxItems)
            {
                errors["Ids"] = BulkIdsTooManyRule;
            }

            return (parsed, errors);
        }

        /// <summary>Turns the spelling a bulk body sent into the operation it names, or null.</summary>
        /// <param name="value">Action as the body spelled it.</param>
        public static ResellerBulkAction? ParseBulkAction(string? value) =>
            value?.Trim().ToLowerInvariant() switch
            {
                "prolong" => ResellerBulkAction.Prolong,
                "change-server" => ResellerBulkAction.ChangeServer,
                "clear-server" => ResellerBulkAction.ClearServer,
                "delete-playlist" => ResellerBulkAction.DeletePlaylist,
                "delete-mag" => ResellerBulkAction.DeleteMag,
                "delete-enigma2" => ResellerBulkAction.DeleteEnigma2,
                _ => null
            };

        /// <summary>Whether a name is one of the four operations a reseller may not run.</summary>
        /// <param name="value">Action as the body spelled it.</param>
        public static bool IsKnownAdminOnlyAction(string? value) =>
            value?.Trim().ToLowerInvariant() is
                "change-tariff" or "change-creator" or "delete" or "block-owner";
    }
}
