using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Utils;

namespace Fluxy.UnitTests.Subscriptions
{
    /// <summary>
    /// The client dashboard's usable rule and its service-name projection.
    /// </summary>
    /// <remarks>
    /// The dashboard accepts both Active and Trial as usable and rejects Blocked and Expired.
    /// These tests compose states through the shared composition so a null expiry is proved
    /// usable rather than assumed from the enum alone.
    /// </remarks>
    public sealed class ClientSubscriptionRulesTests
    {
        private static readonly DateTimeOffset Now = new(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public void ActiveAndTrialAreUsableWhileBlockedAndExpiredAreNot()
        {
            Assert.True(ClientSubscriptionRules.IsUsable(SubscriptionStatus.Active));
            Assert.True(ClientSubscriptionRules.IsUsable(SubscriptionStatus.Trial));
            Assert.False(ClientSubscriptionRules.IsUsable(SubscriptionStatus.Blocked));
            Assert.False(ClientSubscriptionRules.IsUsable(SubscriptionStatus.Expired));
        }

        [Fact]
        public void ANullExpiryIsUsableWhetherActiveOrTrial()
        {
            var active = SubscriptionStatusComposition.Compose(null, false, false, Now);
            var trial = SubscriptionStatusComposition.Compose(null, false, true, Now);

            Assert.Equal(SubscriptionStatus.Active, active);
            Assert.Equal(SubscriptionStatus.Trial, trial);
            Assert.True(ClientSubscriptionRules.IsUsable(active));
            Assert.True(ClientSubscriptionRules.IsUsable(trial));
        }

        [Fact]
        public void ALapsedSubscriptionIsRejectedEvenForATrialOrAnUnblockedOwner()
        {
            var expired = SubscriptionStatusComposition.Compose(Now.AddMinutes(-1), false, true, Now);

            Assert.Equal(SubscriptionStatus.Expired, expired);
            Assert.False(ClientSubscriptionRules.IsUsable(expired));
        }

        [Fact]
        public void ABlockedOwnersSubscriptionIsRejectedWhateverItsTrialFlag()
        {
            var blocked = SubscriptionStatusComposition.Compose(null, true, false, Now);

            Assert.Equal(SubscriptionStatus.Blocked, blocked);
            Assert.False(ClientSubscriptionRules.IsUsable(blocked));
        }

        [Fact]
        public void OnlyPresentServicesAreNamedInAStableOrder()
        {
            Assert.Equal(
                new[]
                {
                    ClientSubscriptionRules.PlaylistService,
                    ClientSubscriptionRules.MagService,
                    ClientSubscriptionRules.Enigma2Service
                },
                ClientSubscriptionRules.PresentServices("playlist", "AA:BB:CC:DD:EE:FF", "11:22:33:44:55:66"));

            Assert.Equal(
                new[] { ClientSubscriptionRules.MagService },
                ClientSubscriptionRules.PresentServices(null, "AA:BB:CC:DD:EE:FF", "  "));

            Assert.Empty(ClientSubscriptionRules.PresentServices(null, null, null));
        }

        [Fact]
        public void IdentifierCapabilityRequiresPresentServicePlanAndPlanSupport()
        {
            var absent = ClientSubscriptionRules.IdentifierCapability(
                servicePresent: false,
                planPresent: true,
                planSupportsService: true);
            var noPlan = ClientSubscriptionRules.IdentifierCapability(
                servicePresent: true,
                planPresent: false,
                planSupportsService: true);
            var unsupported = ClientSubscriptionRules.IdentifierCapability(
                servicePresent: true,
                planPresent: true,
                planSupportsService: false);
            var editable = ClientSubscriptionRules.IdentifierCapability(
                servicePresent: true,
                planPresent: true,
                planSupportsService: true);

            Assert.False(absent.Editable);
            Assert.Equal(ClientIdentifierEditReason.ServiceAbsent, absent.Reason);

            Assert.False(noPlan.Editable);
            Assert.Equal(ClientIdentifierEditReason.PlanMissing, noPlan.Reason);

            Assert.False(unsupported.Editable);
            Assert.Equal(ClientIdentifierEditReason.PlanNotSupported, unsupported.Reason);

            Assert.True(editable.Editable);
            Assert.Equal(ClientIdentifierEditReason.Editable, editable.Reason);
        }

        [Fact]
        public void IdentifierEditingAnswersPerServiceFromPresenceAndPlanSupport()
        {
            var editing = ClientSubscriptionRules.IdentifierEditing(
                playlistId: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                magMac: "AA:BB:CC:DD:EE:FF",
                enigma2Mac: null,
                planPresent: true,
                supportsPlaylist: true,
                supportsMag: false,
                supportsEnigma2: true);

            Assert.True(editing.Playlist.Editable);
            Assert.Equal(ClientIdentifierEditReason.Editable, editing.Playlist.Reason);

            Assert.False(editing.Mag.Editable);
            Assert.Equal(ClientIdentifierEditReason.PlanNotSupported, editing.Mag.Reason);

            Assert.False(editing.Enigma2.Editable);
            Assert.Equal(ClientIdentifierEditReason.ServiceAbsent, editing.Enigma2.Reason);
        }

        [Fact]
        public void PlanLessRowReportsPlanMissingEvenWhenServicesArePresent()
        {
            var editing = ClientSubscriptionRules.IdentifierEditing(
                playlistId: "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa",
                magMac: "AA:BB:CC:DD:EE:FF",
                enigma2Mac: "11-22-33-44-55-66",
                planPresent: false,
                supportsPlaylist: true,
                supportsMag: true,
                supportsEnigma2: true);

            foreach (var capability in new[] { editing.Playlist, editing.Mag, editing.Enigma2 })
            {
                Assert.False(capability.Editable);
                Assert.Equal(ClientIdentifierEditReason.PlanMissing, capability.Reason);
            }
        }

        [Fact]
        public void IdentifierPatchKeepsOnNullRefusesBlankAndReplacesOtherwise()
        {
            Assert.Equal(ClientIdentifierPatchKind.Keep, ClientSubscriptionRules.IdentifierPatchKindOf(null));
            Assert.Equal(ClientIdentifierPatchKind.RefuseEmpty, ClientSubscriptionRules.IdentifierPatchKindOf(string.Empty));
            Assert.Equal(ClientIdentifierPatchKind.RefuseEmpty, ClientSubscriptionRules.IdentifierPatchKindOf("   "));
            Assert.Equal(
                ClientIdentifierPatchKind.Replace,
                ClientSubscriptionRules.IdentifierPatchKindOf("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"));
            Assert.Equal(
                ClientIdentifierPatchKind.Replace,
                ClientSubscriptionRules.IdentifierPatchKindOf("AA-BB-CC-DD-EE-FF"));
        }

        [Fact]
        public void AllowlistPatchKeepsOnNullClearsOnEmptyAndReplacesWholesale()
        {
            var current = new[] { "10.0.0.0/24" };

            Assert.Equal(current, ClientSubscriptionRules.ResolveAllowlist(current, null));
            Assert.Empty(ClientSubscriptionRules.ResolveAllowlist(current, []));
            Assert.Equal(
                new[] { "203.0.113.5", "2001:db8::/32" },
                ClientSubscriptionRules.ResolveAllowlist(current, ["203.0.113.5", "2001:db8::/32"]));
        }

        [Fact]
        public void ForbiddenPatchNamesAreDetectedAndRefusedByTheCamelCaseName()
        {
            string[] minimum =
            [
                "tariffPlanId",
                "tariffPlan",
                "plan",
                "expireAt",
                "maxConnections",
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
                "credits"
            ];

            foreach (var field in minimum)
            {
                Assert.True(ClientSubscriptionRules.IsForbiddenPatchField(field), field);
            }

            foreach (var allowed in new[]
            {
                "playlistId",
                "magMac",
                "enigma2Mac",
                "ipWhitelist",
                "userAgentWhitelist",
                "preferredServerId",
                "clearPreferredServer",
                "isIspLock"
            })
            {
                Assert.False(ClientSubscriptionRules.IsForbiddenPatchField(allowed), allowed);
                Assert.True(ClientSubscriptionRules.IsAllowedPatchField(allowed), allowed);
            }

            var refused = ClientSubscriptionRules.RefusedPatchFields(["plan", "customField"]);
            Assert.Equal(["customField", "plan"], refused.Keys.OrderBy(name => name, StringComparer.Ordinal));
            Assert.All(refused.Values, reasons => Assert.Equal(ClientSubscriptionRules.ForbiddenPatchFieldRule, reasons));
        }

        [Fact]
        public void CanonicalPatchFieldNamesCollapseCaseVariantsAndRefusalsNeverDuplicateKeys()
        {
            Assert.True(ClientSubscriptionRules.IsAllowedPatchField("playlistId"));
            Assert.False(ClientSubscriptionRules.IsAllowedPatchField("PlaylistId"));
            Assert.False(ClientSubscriptionRules.IsAllowedPatchField("PLAYLISTID"));

            Assert.Equal("playlistId", ClientSubscriptionRules.CanonicalPatchFieldName("PlaylistId"));
            Assert.Equal("playlistId", ClientSubscriptionRules.CanonicalPatchFieldName("PLAYLISTID"));
            Assert.Equal("ipWhitelist", ClientSubscriptionRules.CanonicalPatchFieldName("IPWHITELIST"));
            Assert.Equal("preferredServerId", ClientSubscriptionRules.CanonicalPatchFieldName("PreferredServerId"));
            Assert.Equal("preferredServerId", ClientSubscriptionRules.CanonicalPatchFieldName("PREFERREDSERVERID"));
            Assert.Equal("clearPreferredServer", ClientSubscriptionRules.CanonicalPatchFieldName("ClearPreferredServer"));
            Assert.Equal("isIspLock", ClientSubscriptionRules.CanonicalPatchFieldName("IsIspLock"));
            Assert.Equal("tariffPlanId", ClientSubscriptionRules.CanonicalPatchFieldName("TariffPlanId"));
            Assert.Equal("foo", ClientSubscriptionRules.CanonicalPatchFieldName("Foo"));
            Assert.Equal("foo", ClientSubscriptionRules.CanonicalPatchFieldName("foo"));

            var refused = ClientSubscriptionRules.RefusedPatchFields(
            [
                "tariffPlanId",
                "TariffPlanId",
                "foo",
                "Foo",
                "PLAYLISTID"
            ]);

            Assert.Equal(
                ["foo", "playlistId", "tariffPlanId"],
                refused.Keys.OrderBy(name => name, StringComparer.Ordinal));
        }
    }
}
