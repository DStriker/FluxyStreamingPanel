using Fluxy.Application.PublicAccess.Services;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.GeoIp.ReadModels;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.Portal.Enums;
using Fluxy.Core.Portal.Outcomes;
using Fluxy.Core.Portal.Utils;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.UnitTests.PublicAccess;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Portal
{
    /// <summary>
    /// Portal guard classification: handshake no-oracle/suspiciousness, token inspection states,
    /// STB strict classification and Redis unavailability.
    /// </summary>
    public sealed class PortalResolverClassificationTests
    {
        private static readonly DateTimeOffset Now = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        private const string Mac = "AA:BB:CC:DD:EE:FF";
        private static string Token => new('a', 64);

        [Fact]
        public async Task ValidHandshakeIsAllowedAndNotSuspicious()
        {
            var (resolver, repository, store) = Build(Row());

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiGuardRequestHandshake(), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.False(outcome.OpenSuspiciousWindow);
            Assert.Equal(Mac, repository.LookedUpMagMac);
            Assert.Empty(store.Uses);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("not-a-mac")]
        public async Task InvalidHandshakeMacIsAllowedAndSuspicious(string? mac)
        {
            var (resolver, repository, _) = Build(Row());

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiGuardRequestHandshake(mac), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.True(outcome.OpenSuspiciousWindow);
            if (mac == "not-a-mac")
            {
                Assert.Null(repository.LookedUpMagMac);
            }
        }

        [Fact]
        public async Task UnknownHandshakeMacIsAllowedAndSuspicious()
        {
            var (resolver, _, _) = Build(null);

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiGuardRequestHandshake(), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.True(outcome.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task NonHandshakeMissingMalformedTokenIsSuspicious()
        {
            var (resolver, _, store) = Build(Row());

            var missing = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile", token: null), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(missing.Allowed);
            Assert.True(missing.OpenSuspiciousWindow);

            var malformed = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile", token: "short"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(malformed.Allowed);
            Assert.True(malformed.OpenSuspiciousWindow);
            Assert.Empty(store.Uses);
        }

        [Theory]
        [InlineData(PortalSessionState.Missing)]
        [InlineData(PortalSessionState.InvalidHash)]
        [InlineData(PortalSessionState.PendingWrongAction)]
        public async Task MissingInvalidOrWrongPendingInspectionIsSuspicious(
            PortalSessionState state)
        {
            var (resolver, _, store) = Build(Row());
            store.Inspection = new PortalSessionInspection(state, null);

            var outcome = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.True(outcome.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task UnavailableStoreInspectionIsNotSuspicious()
        {
            var (resolver, _, store) = Build(Row());
            store.Inspection = new PortalSessionInspection(PortalSessionState.Unavailable, null);

            var outcome = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.False(outcome.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task ProfiledValidTokenWithoutStbLockIsNotSuspicious()
        {
            var (resolver, _, store) = Build(Row());
            store.Inspection = new PortalSessionInspection(PortalSessionState.Profiled, null);

            var outcome = await resolver.ResolveAsync(
                Request(RequestTemplate("get_all_channels"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.False(outcome.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task PendingStrictStbMatchIsNotSuspiciousMismatchAndMissingAre()
        {
            var (resolver, _, store) = Build(Row(storedStbLock: true, stbDeviceId: "ABC123"));
            store.Inspection = new PortalSessionInspection(PortalSessionState.PendingForProfile, null);

            var match = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile", deviceId: "ABC123"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(match.Allowed);
            Assert.False(match.OpenSuspiciousWindow);

            var mismatch = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile", deviceId: "OTHER"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(mismatch.OpenSuspiciousWindow);

            var missing = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(missing.OpenSuspiciousWindow);

            // The serial fallback is accepted exactly like device_id.
            var serial = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile", deviceId: "ABC123"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.False(serial.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task StrictMissingConfiguredIdIsSuspiciousEvenWhenPresented()
        {
            var (resolver, _, store) = Build(Row(storedStbLock: true, stbDeviceId: null));
            store.Inspection = new PortalSessionInspection(PortalSessionState.PendingForProfile, null);

            var outcome = await resolver.ResolveAsync(
                Request(RequestTemplate("get_profile", deviceId: "ABC123"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task ProfiledStrictStbUsesBoundHashAndSuppliedIdentity()
        {
            var configuredHash = PortalTokens.HashDeviceIdentity("ABC123");
            var (resolver, _, store) = Build(Row(storedStbLock: true, stbDeviceId: "ABC123"));
            store.Inspection = new PortalSessionInspection(PortalSessionState.Profiled, configuredHash);

            var bound = await resolver.ResolveAsync(
                Request(RequestTemplate("get_all_channels"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.False(bound.OpenSuspiciousWindow);

            store.Inspection = new PortalSessionInspection(
                PortalSessionState.Profiled,
                PortalTokens.HashDeviceIdentity("OTHER"));

            var badBound = await resolver.ResolveAsync(
                Request(RequestTemplate("get_all_channels"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(badBound.OpenSuspiciousWindow);

            store.Inspection = new PortalSessionInspection(PortalSessionState.Profiled, configuredHash);

            var badPresented = await resolver.ResolveAsync(
                Request(RequestTemplate("get_all_channels", deviceId: "OTHER"), Token),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(badPresented.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task PendingTokenWithWrongTypeGetProfileIsSuspiciousWrongAction()
        {
            var (resolver, _, store) = Build(Row());
            store.Inspection = new PortalSessionInspection(PortalSessionState.PendingForProfile, null);

            var outcome = await resolver.ResolveAsync(
                new PublicApiGuardRequest
                {
                    AccessKind = PublicApiAccessKind.Portal,
                    MagMac = Mac,
                    PlayToken = Token,
                    PortalType = "vod",
                    PortalAction = "get_profile",
                    RemoteAddress = "203.0.113.5"
                },
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.True(outcome.OpenSuspiciousWindow);
        }

        [Fact]
        public async Task ExistingAccessKindsNeverOpenASuspiciousWindow()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row());
            var resolver = new PublicApiAccessResolver(
                repository,
                new FakePortalSessionStore(),
                new UnknownGeoIp(),
                new FakeTimeProvider(Now),
                NullLogger<PublicApiAccessResolver>.Instance);

            var outcome = await resolver.ResolveAsync(
                new PublicApiGuardRequest
                {
                    AccessKind = PublicApiAccessKind.Mac,
                    MagMac = Mac,
                    RemoteAddress = "203.0.113.5"
                },
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.False(outcome.OpenSuspiciousWindow);
        }

        private static (PublicApiAccessResolver Resolver, FakeSubscriptionRepository Repository, FakePortalSessionStore Store) Build(
            SubscriptionPublicAccessRow? row)
        {
            var repository = new FakeSubscriptionRepository();

            if (row is not null)
            {
                repository.Seed(row);
            }

            var store = new FakePortalSessionStore();
            var resolver = new PublicApiAccessResolver(
                repository,
                store,
                new UnknownGeoIp(),
                new FakeTimeProvider(Now),
                NullLogger<PublicApiAccessResolver>.Instance);

            return (resolver, repository, store);
        }

        private static PublicApiGuardRequest RequestTemplate(
            string action,
            string? token = null,
            string? deviceId = null)
            => new()
            {
                AccessKind = PublicApiAccessKind.Portal,
                MagMac = Mac,
                PlayToken = token ?? Token,
                PortalType = "stb",
                PortalAction = action,
                PortalDeviceId = deviceId,
                RemoteAddress = "203.0.113.5"
            };

        private static PublicApiGuardRequest PublicApiGuardRequestHandshake(string? mac = Mac)
            => new()
            {
                AccessKind = PublicApiAccessKind.Portal,
                MagMac = mac,
                PortalType = "stb",
                PortalAction = "handshake",
                RemoteAddress = "203.0.113.5"
            };

        private static PublicApiGuardRequest Request(PublicApiGuardRequest source, string _)
            => source;

        private static SubscriptionPublicAccessRow Row(
            bool storedStbLock = false,
            string? stbDeviceId = null)
            => new()
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                ExpireAt = Now.AddDays(30),
                OwnerBlocked = false,
                EffectiveTrial = false,
                IpWhitelist = [],
                UserAgentWhitelist = [],
                IsIspLock = false,
                IsCountryLock = false,
                IsStbLock = storedStbLock,
                HasPlan = false,
                StbDeviceId = stbDeviceId
            };

        private sealed class UnknownGeoIp : IGeoIpResolver
        {
            public Task<GeoIpInfo> ResolveAsync(
                string? clientAddress,
                CancellationToken cancellationToken = default)
                => Task.FromResult(GeoIpInfo.Unknown(clientAddress));
        }
    }
}
