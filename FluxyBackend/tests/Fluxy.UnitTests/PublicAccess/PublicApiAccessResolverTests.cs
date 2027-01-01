using Fluxy.Application.PublicAccess.Services;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.GeoIp.ReadModels;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Subscriptions.Rows;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// Public subscription resolution: access shapes, status, effective plan/stored flags,
    /// allowlists, first-resolved pin lifecycle, concurrency and GeoIP unavailability.
    /// </summary>
    public sealed class PublicApiAccessResolverTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        private const string PlaylistId = "0123456789abcdef0123456789abcdef";
        private const string CanonicalMac = "AA:BB:CC:DD:EE:FF";
        private const string PlayToken = "token-value";

        [Fact]
        public async Task PlaylistIdMustBeWellFormedAndFound()
        {
            var repository = new FakeSubscriptionRepository();
            var resolver = Build(repository, geo: null);

            var missing = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId), "203.0.113.5", TestContext.Current.CancellationToken);
            Assert.False(missing.Allowed);
            Assert.Equal(ApiRequestFailureReason.AuthFailed, missing.Reason);
            Assert.True(missing.IsInvalidIncomplete);

            var malformed = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: "NOT-A-PLAYLIST"),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.UnknownId, malformed.Reason);
            Assert.True(malformed.IsInvalidIncomplete);

            var unknown = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.UnknownId, unknown.Reason);
            Assert.Equal(PlaylistId, repository.LookedUpPlaylistId);
        }

        [Fact]
        public async Task PaddedPlaylistIdIsUnknownAndIsNeverLookedUp()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row());
            var resolver = Build(repository, geo: null);

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: " " + PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.False(outcome.Allowed);
            Assert.Equal(ApiRequestFailureReason.UnknownId, outcome.Reason);
            Assert.True(outcome.IsInvalidIncomplete);
            Assert.Null(repository.LookedUpPlaylistId);
        }

        [Fact]
        public async Task MacIsNormalizedAndTokenIsLookedUpExact()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row());
            var resolver = Build(repository, geo: null);

            var mac = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.Mac, mac: "aa-bb-cc-dd-ee-ff"),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(mac.Allowed);
            Assert.Equal(CanonicalMac, repository.LookedUpMagMac);

            var malformedMac = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.Mac, mac: "not-a-mac"),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.UnknownId, malformedMac.Reason);

            var token = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlayToken, playToken: PlayToken),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(token.Allowed);
            Assert.Equal(PlayToken, repository.LookedUpPlayToken);

            var missingToken = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlayToken),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.AuthFailed, missingToken.Reason);
        }

        [Fact]
        public async Task PlaylistIdOrMacPlaylistFormIgnoresAnyPlayToken()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row());
            var resolver = Build(repository, geo: null);

            var outcome = await resolver.ResolveAsync(
                Request(
                    PublicApiAccessKind.PlaylistIdOrMac,
                    playlistId: PlaylistId,
                    playToken: "ignored-token"),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.Equal(PlaylistId, repository.LookedUpPlaylistId);
            Assert.Null(repository.LookedUpMagMac);
            Assert.Null(repository.LookedUpPlayToken);
        }

        [Fact]
        public async Task PlaylistIdOrMacMacFormRequiresAMatchingTokenLookup()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row());
            var resolver = Build(repository, geo: null);

            var allowed = await resolver.ResolveAsync(
                Request(
                    PublicApiAccessKind.PlaylistIdOrMac,
                    playlistId: "aa-bb-cc-dd-ee-ff",
                    playToken: " " + PlayToken + " "),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(allowed.Allowed);
            Assert.Null(repository.LookedUpPlaylistId);
            Assert.Equal(CanonicalMac, repository.LookedUpMagMac);
            Assert.Equal(PlayToken, repository.LookedUpPlayToken);

            var wrongOrOldTokenRepository = new FakeSubscriptionRepository();
            var wrongOrOldToken = Build(wrongOrOldTokenRepository, geo: null).ResolveAsync(
                Request(
                    PublicApiAccessKind.PlaylistIdOrMac,
                    playlistId: CanonicalMac,
                    playToken: "old-token"),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            var refusal = await wrongOrOldToken;
            Assert.False(refusal.Allowed);
            Assert.Equal(ApiRequestFailureReason.AuthFailed, refusal.Reason);
            Assert.True(refusal.IsInvalidIncomplete);
            Assert.Equal(CanonicalMac, wrongOrOldTokenRepository.LookedUpMagMac);
            Assert.Equal("old-token", wrongOrOldTokenRepository.LookedUpPlayToken);
        }

        [Fact]
        public async Task PlaylistIdOrMacMissingOrBlankTokenAndMalformedMacClassifyCorrectly()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row());
            var resolver = Build(repository, geo: null);

            foreach (var token in new[] { null, "", "   " })
            {
                var missing = await resolver.ResolveAsync(
                    Request(
                        PublicApiAccessKind.PlaylistIdOrMac,
                        playlistId: CanonicalMac,
                        playToken: token),
                    "203.0.113.5",
                    TestContext.Current.CancellationToken);

                Assert.False(missing.Allowed);
                Assert.Equal(ApiRequestFailureReason.AuthFailed, missing.Reason);
                Assert.True(missing.IsInvalidIncomplete);
                Assert.Null(repository.LookedUpMagMac);
            }

            var malformed = await resolver.ResolveAsync(
                Request(
                    PublicApiAccessKind.PlaylistIdOrMac,
                    playlistId: "not-a-mac",
                    playToken: PlayToken),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.Equal(ApiRequestFailureReason.UnknownId, malformed.Reason);
            Assert.True(malformed.IsInvalidIncomplete);

            var blankAccess = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistIdOrMac, playlistId: "  ", playToken: PlayToken),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.Equal(ApiRequestFailureReason.AuthFailed, blankAccess.Reason);
            Assert.True(blankAccess.IsInvalidIncomplete);
        }

        [Fact]
        public async Task PlaylistIdOrMacMacFormStillAppliesStatusAndFlagDenials()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(expireAt: Now.AddSeconds(-1)));
            var resolver = Build(repository, geo: null);

            var expired = await resolver.ResolveAsync(
                Request(
                    PublicApiAccessKind.PlaylistIdOrMac,
                    playlistId: CanonicalMac,
                    playToken: PlayToken),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.False(expired.Allowed);
            Assert.Equal(ApiRequestFailureReason.SubscriptionExpired, expired.Reason);
            Assert.False(expired.IsInvalidIncomplete);
        }

        [Fact]
        public async Task StatusDenialsAreValidIdentityDenials()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(expireAt: Now.AddSeconds(-1)));
            var resolver = Build(repository, geo: null);

            var expired = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.SubscriptionExpired, expired.Reason);
            Assert.False(expired.IsInvalidIncomplete);

            repository.Seed(Row(ownerBlocked: true));
            var blocked = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.UserBlocked, blocked.Reason);
            Assert.False(blocked.IsInvalidIncomplete);
        }

        [Fact]
        public async Task AllowInactiveSubscriptionAdmitsExpiredAndBlockedSubscriptions()
        {
            var repository = new FakeSubscriptionRepository();
            var resolver = Build(repository, geo: null);

            repository.Seed(Row(expireAt: Now.AddSeconds(-1)));
            var expired = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, allowInactiveSubscription: true),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(expired.Allowed);

            repository.Seed(Row(ownerBlocked: true));
            var blocked = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, allowInactiveSubscription: true),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(blocked.Allowed);
        }

        [Fact]
        public async Task AllowInactiveSubscriptionStillEnforcesAllowlistsAndEffectiveFlags()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(
                expireAt: Now.AddSeconds(-1),
                userAgentWhitelist: ["AllowedBot/1.0"]));
            var resolver = Build(repository, geo: null);

            var agentDenied = await resolver.ResolveAsync(
                Request(
                    PublicApiAccessKind.PlaylistId,
                    playlistId: PlaylistId,
                    userAgent: "OtherBot/1.0",
                    allowInactiveSubscription: true),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.False(agentDenied.Allowed);
            Assert.Equal(ApiRequestFailureReason.UserAgentRestricted, agentDenied.Reason);

            repository.Seed(Row(
                expireAt: Now.AddSeconds(-1),
                ipWhitelist: ["198.51.100.0/24"]));
            var ipDenied = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, allowInactiveSubscription: true),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.False(ipDenied.Allowed);
            Assert.Equal(ApiRequestFailureReason.IpRestricted, ipDenied.Reason);
        }

        [Fact]
        public async Task InactiveSubscriptionNeverWritesANewPinButComparesExistingPins()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(
                expireAt: Now.AddSeconds(-1),
                storedCountryLock: true,
                storedIspLock: true));
            var geo = new MutableGeo(new GeoIpInfo { CountryCode = "DE", Organization = "Provider A" });
            var resolver = Build(repository, geo: geo.Resolve);

            var first = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, allowInactiveSubscription: true),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(first.Allowed);
            Assert.Null(repository.PinnedCountryCode);
            Assert.Null(repository.PinnedIsp);
            Assert.Equal(0, repository.SetPinsCalls);

            // An existing pin still denies a mismatch, even though the subscription is inactive.
            repository.Seed(Row(
                expireAt: Now.AddSeconds(-1),
                storedCountryLock: true,
                pinnedCountryCode: "FR"));
            geo.Info = new GeoIpInfo { CountryCode = "US", Organization = "Provider A" };

            var mismatch = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, allowInactiveSubscription: true),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.False(mismatch.Allowed);
            Assert.Equal(ApiRequestFailureReason.CountryRestricted, mismatch.Reason);
            Assert.Equal(0, repository.SetPinsCalls);
        }

        [Fact]
        public async Task InactiveSubscriptionStillClearsPinsOfDisabledFlags()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(
                expireAt: Now.AddSeconds(-1),
                storedCountryLock: false,
                storedIspLock: false,
                pinnedCountryCode: "DE",
                pinnedIsp: "Old Provider"));
            var resolver = Build(repository, geo: (_, _) => Task.FromResult(new GeoIpInfo
            {
                CountryCode = "US",
                Organization = "Other Provider"
            }));

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, allowInactiveSubscription: true),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.Contains((true, true), repository.ClearCalls);
            Assert.Null(repository.PinnedCountryCode);
            Assert.Null(repository.PinnedIsp);
            Assert.Equal(0, repository.SetPinsCalls);
        }

        [Fact]
        public async Task PlanFactsDeriveCountryAndStbLocksWhileIspLockStaysStored()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(
                hasPlan: true,
                storedCountryLock: false,
                storedStbLock: false,
                storedIspLock: true,
                allowMultipleCountries: false,
                strictStbDeviceId: true));
            var resolver = Build(repository, geo: (_, _) => Task.FromResult(new GeoIpInfo
            {
                CountryCode = "DE",
                Organization = "Example Telecom"
            }));

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.True(outcome.EffectiveStbLock);
            Assert.Equal("DE", repository.PinnedCountryCode);
            Assert.Equal("Example Telecom", repository.PinnedIsp);
        }

        [Fact]
        public async Task EffectiveFlagsOffSkipTheirChecksAndClearStalePins()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(
                storedCountryLock: false,
                storedIspLock: false,
                pinnedCountryCode: "DE",
                pinnedIsp: "Old Provider"));
            var resolver = Build(repository, geo: (_, _) => Task.FromResult(new GeoIpInfo
            {
                CountryCode = "US",
                Organization = "Other Provider"
            }));

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.Contains((true, true), repository.ClearCalls);
            Assert.Null(repository.PinnedCountryCode);
            Assert.Null(repository.PinnedIsp);
        }

        [Fact]
        public async Task FirstValidRequestPinsAndLaterMismatchDenies()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(storedCountryLock: true, storedIspLock: true));
            var geo = new MutableGeo(new GeoIpInfo { CountryCode = "DE", Organization = "Provider A" });
            var resolver = Build(repository, geo: geo.Resolve);

            var first = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(first.Allowed);
            Assert.Equal("DE", repository.PinnedCountryCode);
            Assert.Equal("Provider A", repository.PinnedIsp);

            geo.Info = new GeoIpInfo { CountryCode = "de", Organization = " provider a " };
            var caseInsensitive = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(caseInsensitive.Allowed);

            geo.Info = new GeoIpInfo { CountryCode = "US", Organization = "Provider A" };
            var countryMismatch = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.CountryRestricted, countryMismatch.Reason);

            geo.Info = new GeoIpInfo { CountryCode = "DE", Organization = "Provider B" };
            var ispMismatch = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.IspRestricted, ispMismatch.Reason);
        }

        [Fact]
        public async Task ReEnablingALockPinsAgainOnTheNextValidRequest()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(
                storedCountryLock: false,
                storedIspLock: false,
                pinnedCountryCode: "DE",
                pinnedIsp: "Provider A"));
            var resolver = Build(repository, geo: (_, _) => Task.FromResult(new GeoIpInfo
            {
                CountryCode = "DE",
                Organization = "Provider A"
            }));

            var disabled = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(disabled.Allowed);

            repository.Row = Row(storedCountryLock: true, storedIspLock: true);
            var reenabled = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(reenabled.Allowed);
            Assert.Equal("DE", repository.PinnedCountryCode);
            Assert.Equal("Provider A", repository.PinnedIsp);
            Assert.True(repository.SetPinsCalls >= 1);
        }

        [Fact]
        public async Task GeoIpUnavailableCreatesNoPinAndDoesNotDeny()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(storedCountryLock: true, storedIspLock: true));
            var resolver = Build(repository, geo: (ip, _) => Task.FromResult(GeoIpInfo.Unknown(ip)));

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.Null(repository.PinnedCountryCode);
            Assert.Null(repository.PinnedIsp);
            Assert.Equal(0, repository.SetPinsCalls);
        }

        [Fact]
        public async Task MissingProviderOnAnIspLockedSubscriptionDoesNotPinOrDeny()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(storedIspLock: true));
            var resolver = Build(repository, geo: (_, _) => Task.FromResult(new GeoIpInfo
            {
                CountryCode = "DE",
                Organization = null
            }));

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.Null(repository.PinnedIsp);
        }

        [Fact]
        public async Task IpWhitelistAcceptsExactAndCidrMatchesAndRefusesOutside()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(ipWhitelist: ["203.0.113.0/24", "2001:db8::/32"]));
            var resolver = Build(repository, geo: null);

            var v4 = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.44",
                TestContext.Current.CancellationToken);
            Assert.True(v4.Allowed);

            var v6 = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "2001:db8::1",
                TestContext.Current.CancellationToken);
            Assert.True(v6.Allowed);

            var outside = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "198.51.100.7",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.IpRestricted, outside.Reason);
        }

        [Fact]
        public async Task UserAgentWhitelistIsCaseInsensitiveFullStringOnly()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(userAgentWhitelist: ["MAG200/1.0"]));
            var resolver = Build(repository, geo: null);

            var exact = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, userAgent: "mag200/1.0"),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.True(exact.Allowed);

            var extra = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId, userAgent: "mag200/1.0 extra"),
                "203.0.113.5",
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.UserAgentRestricted, extra.Reason);
        }

        [Fact]
        public async Task StbLockIsRecordedButNotEnforced()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(storedStbLock: true, magMac: null, playToken: null));
            var resolver = Build(repository, geo: null);

            var outcome = await resolver.ResolveAsync(
                Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                "203.0.113.5",
                TestContext.Current.CancellationToken);

            Assert.True(outcome.Allowed);
            Assert.True(outcome.EffectiveStbLock);
        }

        [Fact]
        public async Task ConcurrentFirstRequestsShareTheFirstWriterPin()
        {
            var repository = new FakeSubscriptionRepository();
            repository.Seed(Row(storedCountryLock: true));
            var resolver = Build(repository, geo: (_, _) => Task.FromResult(new GeoIpInfo
            {
                CountryCode = "DE"
            }));

            var tasks = Enumerable.Range(0, 8)
                .Select(_ => resolver.ResolveAsync(
                    Request(PublicApiAccessKind.PlaylistId, playlistId: PlaylistId),
                    "203.0.113.5",
                    TestContext.Current.CancellationToken))
                .ToArray();

            var outcomes = await Task.WhenAll(tasks);

            Assert.All(outcomes, outcome => Assert.True(outcome.Allowed));
            Assert.Equal("DE", repository.PinnedCountryCode);
        }

        private static PublicApiAccessResolver Build(
            FakeSubscriptionRepository repository,
            Func<string?, CancellationToken, Task<GeoIpInfo>>? geo,
            string[]? trustedProxies = null)
            => new(
                repository,
                new FakePortalSessionStore(),
                new DelegateGeoIp(geo ?? ((ip, _) => Task.FromResult(GeoIpInfo.Unknown(ip)))),
                new FakeTimeProvider(Now),
                NullLogger<PublicApiAccessResolver>.Instance);

        private static PublicApiGuardRequest Request(
            PublicApiAccessKind kind,
            string? playlistId = null,
            string? mac = null,
            string? playToken = null,
            string? userAgent = null,
            bool allowInactiveSubscription = false)
            => new()
            {
                AccessKind = kind,
                PlaylistId = playlistId,
                MagMac = mac,
                PlayToken = playToken,
                UserAgent = userAgent,
                RemoteAddress = "203.0.113.5",
                AllowInactiveSubscription = allowInactiveSubscription
            };

        private static SubscriptionPublicAccessRow Row(
            DateTimeOffset? expireAt = null,
            bool ownerBlocked = false,
            bool effectiveTrial = false,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null,
            bool storedIspLock = false,
            bool storedCountryLock = false,
            bool storedStbLock = false,
            string? pinnedCountryCode = null,
            string? pinnedIsp = null,
            bool hasPlan = false,
            bool? allowMultipleCountries = null,
            bool? strictStbDeviceId = null,
            string? magMac = null,
            string? playToken = null)
            => new()
            {
                Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
                ExpireAt = expireAt ?? Now.AddDays(30),
                OwnerBlocked = ownerBlocked,
                EffectiveTrial = effectiveTrial,
                IpWhitelist = ipWhitelist ?? [],
                UserAgentWhitelist = userAgentWhitelist ?? [],
                IsIspLock = storedIspLock,
                IsCountryLock = storedCountryLock,
                IsStbLock = storedStbLock,
                PinnedCountryCode = pinnedCountryCode,
                PinnedIsp = pinnedIsp,
                HasPlan = hasPlan,
                AllowMultipleCountries = allowMultipleCountries,
                StrictStbDeviceId = strictStbDeviceId
            };

        private sealed class DelegateGeoIp : IGeoIpResolver
        {
            private readonly Func<string?, CancellationToken, Task<GeoIpInfo>> _resolve;

            public DelegateGeoIp(Func<string?, CancellationToken, Task<GeoIpInfo>> resolve)
                => _resolve = resolve;

            public Task<GeoIpInfo> ResolveAsync(
                string? clientAddress,
                CancellationToken cancellationToken = default)
                => _resolve(clientAddress, cancellationToken);
        }

        private sealed class MutableGeo
        {
            public MutableGeo(GeoIpInfo info) => Info = info;

            public GeoIpInfo Info { get; set; }

            public Task<GeoIpInfo> Resolve(string? ip, CancellationToken cancellationToken)
                => Task.FromResult(Info with { Ip = ip });
        }
    }
}
