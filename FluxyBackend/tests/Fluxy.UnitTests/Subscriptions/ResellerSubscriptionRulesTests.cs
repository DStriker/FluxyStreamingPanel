using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Models;
using Fluxy.Core.Users.Utils;

namespace Fluxy.UnitTests.Subscriptions
{
    /// <summary>
    /// The rules only the reseller surface has: who may be an owner and how the lookup answers a
    /// miss, the plan allowlist, the patch allowlist and the bulk allowlist.
    /// </summary>
    /// <remarks>
    /// Pure rules, tested without a host: the create and the lookup share the owner rule, so a
    /// single matrix proves both. The sentences are pinned literally where the wording is part of
    /// the contract a client renders.
    /// </remarks>
    public sealed class ResellerSubscriptionRulesTests
    {
        private static readonly Guid Reseller = Guid.Parse("00000000-0000-0000-0000-00000000d001");

        [Fact]
        public void TheCallerItselfResolvesAsAnOwner()
        {
            var account = Account(Reseller, "seller", UserRole.Reseller);

            var resolution = ResellerSubscriptionRules.ResolveOwner(Reseller, account);

            Assert.True(resolution.Found);
            Assert.Equal(Reseller, resolution.Id);
            Assert.Equal("seller", resolution.Username);
            Assert.Equal(UserRole.Reseller, resolution.Role);
        }

        [Fact]
        public void AClientResolvesAsAnOwner()
        {
            var client = Account(Guid.NewGuid(), "buyer", UserRole.Client);

            var resolution = ResellerSubscriptionRules.ResolveOwner(Reseller, client);

            Assert.True(resolution.Found);
            Assert.Equal(client.Id, resolution.Id);
        }

        [Fact]
        public void AnAdministratorAnotherResellerAndAnUnknownNameDoNotResolve()
        {
            var admin = Account(Guid.NewGuid(), "operator", UserRole.Admin);
            var otherReseller = Account(Guid.NewGuid(), "rival", UserRole.Reseller);

            foreach (var account in new User?[] { admin, otherReseller, null })
            {
                var resolution = ResellerSubscriptionRules.ResolveOwner(Reseller, account);

                Assert.False(resolution.Found);
                Assert.Null(resolution.Id);
                Assert.Null(resolution.Username);
                Assert.Null(resolution.Role);
            }
        }

        [Fact]
        public void TheOwnerRuleIsSelfOrAClientAndNothingElse()
        {
            Assert.True(ResellerSubscriptionRules.CanBeOwnedBy(
                Reseller,
                Reseller,
                UserRole.Reseller));
            Assert.True(ResellerSubscriptionRules.CanBeOwnedBy(
                Reseller,
                Guid.NewGuid(),
                UserRole.Client));
            Assert.False(ResellerSubscriptionRules.CanBeOwnedBy(
                Reseller,
                Guid.NewGuid(),
                UserRole.Admin));
            Assert.False(ResellerSubscriptionRules.CanBeOwnedBy(
                Reseller,
                Guid.NewGuid(),
                UserRole.Reseller));
        }

        [Fact]
        public void APlanIsAvailableToTheOwnersGroupTheSameWayTheAdminCreateDecidesIt()
        {
            var ownerGroup = Guid.NewGuid();
            var plan = PlanContext([ownerGroup]);

            Assert.True(ResellerSubscriptionRules.IsPlanAvailable(plan, ownerGroup));
            Assert.False(ResellerSubscriptionRules.IsPlanAvailable(plan, Guid.NewGuid()));
        }

        [Fact]
        public void APlanOwnedFieldIsRefusedByItsCamelCaseName()
        {
            var errors = ResellerSubscriptionRules.RefusedPatchFields(["tariffPlanId", "expireAt"]);

            Assert.Equal(2, errors.Count);
            Assert.True(errors.ContainsKey("tariffPlanId"));
            Assert.True(errors.ContainsKey("expireAt"));
            Assert.Same(ResellerSubscriptionRules.ForbiddenFieldRule, errors["tariffPlanId"]);
        }

        [Fact]
        public void AnOwnerFieldGetsTheOwnerImmutableSentence()
        {
            var errors = ResellerSubscriptionRules.RefusedPatchFields(["ownerId", "ownerUsername"]);

            Assert.Equal(2, errors.Count);
            Assert.Same(ResellerSubscriptionRules.OwnerImmutableRule, errors["ownerId"]);
            Assert.Same(ResellerSubscriptionRules.OwnerImmutableRule, errors["ownerUsername"]);
        }

        [Fact]
        public void AllowedFieldsAreNotRefused()
        {
            var errors = ResellerSubscriptionRules.RefusedPatchFields(
                ["playlistId", "magMac", "enigma2Mac", "ipWhitelist", "userAgentWhitelist"]);

            Assert.Empty(errors);
        }

        [Theory]
        [InlineData("prolong", ResellerBulkAction.Prolong)]
        [InlineData("change-server", ResellerBulkAction.ChangeServer)]
        [InlineData("clear-server", ResellerBulkAction.ClearServer)]
        [InlineData("delete-playlist", ResellerBulkAction.DeletePlaylist)]
        [InlineData("delete-mag", ResellerBulkAction.DeleteMag)]
        [InlineData("delete-enigma2", ResellerBulkAction.DeleteEnigma2)]
        public void TheSixAllowedActionsResolve(string text, ResellerBulkAction expected)
        {
            var (action, errors) = ResellerSubscriptionRules.ValidateBulkBody(
                text,
                [Guid.NewGuid()]);

            Assert.Equal(expected, action);
            Assert.Empty(errors);
        }

        [Theory]
        [InlineData("change-tariff")]
        [InlineData("change-creator")]
        [InlineData("delete")]
        [InlineData("block-owner")]
        public void TheFourAdminOnlyActionsAreRefusedByName(string text)
        {
            var (action, errors) = ResellerSubscriptionRules.ValidateBulkBody(
                text,
                [Guid.NewGuid()]);

            Assert.Null(action);
            Assert.Same(ResellerSubscriptionRules.BulkActionRefusedRule, errors["Action"]);
        }

        [Fact]
        public void AnUnknownActionIsRefusedAsUnknown()
        {
            var (action, errors) = ResellerSubscriptionRules.ValidateBulkBody(
                "explode",
                [Guid.NewGuid()]);

            Assert.Null(action);
            Assert.Same(ResellerSubscriptionRules.BulkActionUnknownRule, errors["Action"]);
        }

        [Fact]
        public void AnEmptySelectionIsRefused()
        {
            var (action, errors) = ResellerSubscriptionRules.ValidateBulkBody("prolong", []);

            Assert.Equal(ResellerBulkAction.Prolong, action);
            Assert.Same(ResellerSubscriptionRules.BulkIdsRequiredRule, errors["Ids"]);
        }

        [Fact]
        public void MoreThanOnePagesWorthOfIdsIsRefused()
        {
            var ids = Enumerable
                .Range(0, Core.Subscriptions.Utils.SubscriptionBulkLimits.MaxItems + 1)
                .Select(_ => Guid.NewGuid())
                .ToList();

            var (action, errors) = ResellerSubscriptionRules.ValidateBulkBody("prolong", ids);

            Assert.Equal(ResellerBulkAction.Prolong, action);
            Assert.Same(ResellerSubscriptionRules.BulkIdsTooManyRule, errors["Ids"]);
        }

        [Fact]
        public void TheForbiddenPatchListNamesEveryPlanAndOwnerField()
        {
            // A regression guard: the transport refuses a *sent* forbidden field, and it can only
            // refuse what this list names. The owner fields and every plan-owned knob must be here.
            Assert.Contains("tariffPlanId", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("clearTariffPlan", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("expireAt", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("maxConnections", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("clearMaxConnections", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("outputFormats", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("bouquetIds", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("isRestreamer", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("isStbLock", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("isCountryLock", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("isTrial", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("isIspLock", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("resellerId", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("ownerId", ResellerSubscriptionRules.ForbiddenPatchFields);
            Assert.Contains("ownerUsername", ResellerSubscriptionRules.ForbiddenPatchFields);
        }

        private static User Account(Guid id, string username, UserRole role) => new()
        {
            Id = id,
            Username = username,
            Email = $"{username}@example.test",
            PasswordHash = "not-a-real-hash",
            GroupId = Guid.NewGuid(),
            GroupName = "Group",
            Role = role,
            Status = UserStatus.Registered,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        private static SubscriptionPlanContext PlanContext(IReadOnlyList<Guid> userGroupIds) => new()
        {
            Id = Guid.NewGuid(),
            Name = "Monthly",
            IsTrial = false,
            Cost = 100,
            DurationValue = 1,
            DurationUnit = TariffPlanDurationUnit.Months,
            SupportsM3u = true,
            SupportsMag = true,
            SupportsEnigma2 = true,
            StrictStbDeviceId = false,
            AllowRestream = false,
            MaxConnections = 2,
            AllowMultipleCountries = true,
            OutputMpegTs = true,
            OutputHls = false,
            UserGroupIds = userGroupIds,
            BouquetIds = []
        };
    }
}
