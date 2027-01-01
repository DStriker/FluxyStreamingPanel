using System.Net;
using Fluxy.Application.PublicAccess.Services;
using Fluxy.Core.Blacklists.Commands;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Blacklists.Models;
using Fluxy.Core.Blacklists.ReadModels;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.GeoIp.ReadModels;
using Fluxy.Core.PublicAccess.Enums;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Models;
using Fluxy.Core.PublicAccess.Options;
using Fluxy.Core.PublicAccess.Outcomes;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Interfaces;
using Fluxy.UnitTests.Settings;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// The shared public-API guard's fixed order and throttle matrix: blacklist short-circuit,
    /// missing user agent and invalid access opening the window, valid-identity denials not
    /// opening one, one failure row per refusal, and fail-closed throttle store failures.
    /// </summary>
    public sealed class PublicApiGuardTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task ABlacklistedRequestShortCircuitsWithoutThrottleOrAccessWork()
        {
            var entries = new FakeEntries
            {
                Active =
                [
                    Entry(BlacklistType.Ip, "203.0.113.5")
                ]
            };
            var access = new FakeAccess(() => throw new InvalidOperationException("access must not run"));
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var guard = Build(entries, access, throttle, recorder);

            var decision = await guard.EvaluateAsync(Request(
                remote: "203.0.113.5",
                playlistId: "0123456789abcdef0123456789abcdef",
                userAgent: "Mozilla/5.0"), TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Equal(ApiRequestFailureReason.Blacklisted, decision.Reason);
            Assert.Equal("203.0.113.5", decision.ClientAddress);
            Assert.Equal(1, entries.Incremented);
            Assert.Equal(0, throttle.Calls);
            Assert.Single(recorder.Recorded);
            Assert.Equal(ApiRequestFailureReason.Blacklisted, recorder.Recorded[0].Reason);
            Assert.Equal("0123456789abcdef0123456789abcdef", recorder.Recorded[0].SubscriptionData);
        }

        [Fact]
        public async Task MissingUserAgentOpensTheWindowAndRecordsUserAgentRequired()
        {
            var entries = new FakeEntries();
            var access = new FakeAccess(() => throw new InvalidOperationException("access must not run"));
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var guard = Build(
                entries,
                access,
                throttle,
                recorder,
                requireUserAgent: true);

            var decision = await guard.EvaluateAsync(
                Request(remote: "203.0.113.5", playlistId: "0123456789abcdef0123456789abcdef", userAgent: "   "),
                TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Equal(ApiRequestFailureReason.UserAgentRequired, decision.Reason);
            Assert.Equal(1, throttle.Calls);
            Assert.True(throttle.LastOpenWindow);
            Assert.Single(recorder.Recorded);
            Assert.Equal(ApiRequestFailureReason.UserAgentRequired, recorder.Recorded[0].Reason);
        }

        [Fact]
        public async Task MissingUserAgentBecomesRateLimitedWhenTheWindowTriggersABan()
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.RateLimited);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.NoIdentity()),
                throttle,
                recorder,
                requireUserAgent: true);

            var decision = await guard.EvaluateAsync(
                Request(userAgent: null), TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Equal(ApiRequestFailureReason.RateLimited, decision.Reason);
            Assert.Single(recorder.Recorded);
            Assert.Equal(ApiRequestFailureReason.RateLimited, recorder.Recorded[0].Reason);
        }

        [Fact]
        public async Task AUserAgentSatisfiesTheRequirementAndReachesAccessResolution()
        {
            var access = new FakeAccess(() => PublicApiAccessOutcome.Permit(Guid.NewGuid(), effectiveStbLock: false));
            var guard = Build(
                new FakeEntries(),
                access,
                new FakeThrottle(_ => PublicApiThrottleAction.Allowed),
                new FakeRecorder(),
                requireUserAgent: true);

            var decision = await guard.EvaluateAsync(
                Request(userAgent: "Mozilla/5.0"), TestContext.Current.CancellationToken);

            Assert.True(decision.Allowed);
            Assert.Equal(1, access.Calls);
        }

        [Theory]
        [InlineData(ApiRequestFailureReason.UnknownId)]
        [InlineData(ApiRequestFailureReason.AuthFailed)]
        public async Task InvalidAccessOpensTheWindowAndKeepsItsOwnReason(ApiRequestFailureReason reason)
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Invalid(reason)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(playlistId: "not-a-playlist"), TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Equal(reason, decision.Reason);
            Assert.True(throttle.LastOpenWindow);
            Assert.Single(recorder.Recorded);
            Assert.Equal(reason, recorder.Recorded[0].Reason);
        }

        [Fact]
        public async Task InvalidAccessBecomesRateLimitedWhenTheLimitIsExceeded()
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.RateLimited);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.UnknownId)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(playlistId: "not-a-playlist"), TestContext.Current.CancellationToken);

            Assert.Equal(ApiRequestFailureReason.RateLimited, decision.Reason);
            Assert.True(throttle.LastOpenWindow);
            Assert.Single(recorder.Recorded);
            Assert.Equal(ApiRequestFailureReason.RateLimited, recorder.Recorded[0].Reason);
        }

        [Theory]
        [InlineData(ApiRequestFailureReason.SubscriptionExpired)]
        [InlineData(ApiRequestFailureReason.UserBlocked)]
        [InlineData(ApiRequestFailureReason.IpRestricted)]
        [InlineData(ApiRequestFailureReason.UserAgentRestricted)]
        [InlineData(ApiRequestFailureReason.CountryRestricted)]
        [InlineData(ApiRequestFailureReason.IspRestricted)]
        public async Task ValidIdentityDenialsDoNotOpenAWindow(ApiRequestFailureReason reason)
        {
            var subscriptionId = Guid.NewGuid();
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Denied(reason, subscriptionId, effectiveStbLock: true)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(playlistId: "0123456789abcdef0123456789abcdef"),
                TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Equal(reason, decision.Reason);
            Assert.Equal(1, throttle.Calls);
            Assert.False(throttle.LastOpenWindow);
            Assert.Equal(subscriptionId, decision.SubscriptionId);
            Assert.True(decision.EffectiveStbLock);
            Assert.Equal(reason, Assert.Single(recorder.Recorded).Reason);
        }

        [Fact]
        public async Task FlagDenialInsideAnActiveWindowCountsTowardTheTriggeredBan()
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.RateLimited);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Denied(
                    ApiRequestFailureReason.IpRestricted,
                    Guid.NewGuid(),
                    effectiveStbLock: false)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(playlistId: "0123456789abcdef0123456789abcdef"),
                TestContext.Current.CancellationToken);

            Assert.Equal(ApiRequestFailureReason.RateLimited, decision.Reason);
            Assert.False(throttle.LastOpenWindow);
            Assert.Equal(ApiRequestFailureReason.RateLimited, Assert.Single(recorder.Recorded).Reason);
        }

        [Fact]
        public async Task AValidRequestWithoutAnActiveWindowPassesAndRecordsNothing()
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var subscriptionId = Guid.NewGuid();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Permit(subscriptionId, effectiveStbLock: false)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(playlistId: "0123456789abcdef0123456789abcdef"),
                TestContext.Current.CancellationToken);

            Assert.True(decision.Allowed);
            Assert.Null(decision.Reason);
            Assert.Equal(subscriptionId, decision.SubscriptionId);
            Assert.Equal("203.0.113.5", decision.ClientAddress);
            Assert.Equal(1, throttle.Calls);
            Assert.False(throttle.LastOpenWindow);
            Assert.Empty(recorder.Recorded);
        }

        [Fact]
        public async Task AThrottleStoreFailureFailsClosedForAnInvalidRequest()
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.StoreUnavailable);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.UnknownId)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(playlistId: "not-a-playlist"),
                TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Equal(ApiRequestFailureReason.RateLimited, decision.Reason);
            Assert.Equal(ApiRequestFailureReason.RateLimited, Assert.Single(recorder.Recorded).Reason);
        }

        [Fact]
        public async Task ABlacklistReadFailureFailsOpenWithNoMatch()
        {
            var entries = new FakeEntries { ThrowOnRead = true };
            var access = new FakeAccess(() => PublicApiAccessOutcome.Permit(Guid.NewGuid(), false));
            var recorder = new FakeRecorder();
            var guard = Build(
                entries,
                access,
                new FakeThrottle(_ => PublicApiThrottleAction.Allowed),
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(remote: "203.0.113.5", playlistId: "0123456789abcdef0123456789abcdef"),
                TestContext.Current.CancellationToken);

            Assert.True(decision.Allowed);
            Assert.Equal(1, access.Calls);
            Assert.Empty(recorder.Recorded);
        }

        [Fact]
        public async Task AnUntrustedForwardedAddressIsIgnoredForTheBlacklistAndFailureRow()
        {
            var entries = new FakeEntries
            {
                Active =
                [
                    Entry(BlacklistType.Ip, "198.51.100.7")
                ]
            };
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var guard = Build(
                entries,
                new FakeAccess(() => PublicApiAccessOutcome.Permit(Guid.NewGuid(), false)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                Request(
                    remote: "203.0.113.5",
                    forwardedFor: "198.51.100.7",
                    playlistId: "0123456789abcdef0123456789abcdef"),
                TestContext.Current.CancellationToken);

            Assert.True(decision.Allowed);
            Assert.Empty(recorder.Recorded);
        }

        [Fact]
        public async Task ATrustedForwardedAddressIsUsedForBlacklistAndFailureRow()
        {
            var entries = new FakeEntries
            {
                Active =
                [
                    Entry(BlacklistType.Ip, "198.51.100.7")
                ]
            };
            var recorder = new FakeRecorder();
            var guard = Build(
                entries,
                new FakeAccess(() => throw new InvalidOperationException("blacklisted must short-circuit")),
                new FakeThrottle(_ => PublicApiThrottleAction.Allowed),
                recorder,
                trustedProxies: ["203.0.113.0/24"]);

            var decision = await guard.EvaluateAsync(
                Request(
                    remote: "203.0.113.5",
                    forwardedFor: "198.51.100.7, 203.0.113.5",
                    playlistId: "0123456789abcdef0123456789abcdef"),
                TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Equal(ApiRequestFailureReason.Blacklisted, decision.Reason);
            Assert.Equal("198.51.100.7", Assert.Single(recorder.Recorded).Ip);
        }

        [Fact]
        public async Task SpeechAndUserAgentBlacklistEntriesMatchTheWholeValue()
        {
            var entries = new FakeEntries
            {
                Active =
                [
                    Entry(BlacklistType.Isp, "Example Telecom"),
                    Entry(BlacklistType.UserAgent, "curl/8.0")
                ]
            };
            var guard = Build(
                entries,
                new FakeAccess(() => throw new InvalidOperationException("blacklisted must short-circuit")),
                new FakeThrottle(_ => PublicApiThrottleAction.Allowed),
                new FakeRecorder(),
                geo: (ip, _) => Task.FromResult(new GeoIpInfo
                {
                    Ip = ip,
                    Organization = "Example Telecom"
                }));

            var byIsp = await guard.EvaluateAsync(
                Request(remote: "203.0.113.5", userAgent: "Mozilla/5.0"),
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.Blacklisted, byIsp.Reason);

            var byAgent = await guard.EvaluateAsync(
                Request(remote: "203.0.113.6", userAgent: "curl/8.0"),
                TestContext.Current.CancellationToken);
            Assert.Equal(ApiRequestFailureReason.Blacklisted, byAgent.Reason);
        }

        [Fact]
        public async Task GeoIpUnavailableDisablesIspBlacklistMatchingOnly()
        {
            var entries = new FakeEntries
            {
                Active =
                [
                    Entry(BlacklistType.Isp, "Example Telecom")
                ]
            };
            var guard = Build(
                entries,
                new FakeAccess(() => PublicApiAccessOutcome.Permit(Guid.NewGuid(), false)),
                new FakeThrottle(_ => PublicApiThrottleAction.Allowed),
                new FakeRecorder(),
                geo: (ip, _) => Task.FromResult(GeoIpInfo.Unknown(ip)));

            var decision = await guard.EvaluateAsync(
                Request(remote: "203.0.113.5"),
                TestContext.Current.CancellationToken);

            Assert.True(decision.Allowed);
        }

        private static PublicApiGuard Build(
            FakeEntries entries,
            FakeAccess access,
            FakeThrottle throttle,
            FakeRecorder recorder,
            bool requireUserAgent = false,
            string[]? trustedProxies = null,
            Func<string?, CancellationToken, Task<GeoIpInfo>>? geo = null)
        {
            var settings = new FakeSettingsSnapshotProvider(
                FakeSettingsSnapshotProvider.DefaultApplication() with
                {
                    RequireUserAgent = requireUserAgent
                });

            return new PublicApiGuard(
                Options.Create(new PublicApiOptions { TrustedProxies = trustedProxies ?? [] }),
                settings,
                entries,
                access,
                throttle,
                recorder,
                new FakeFirewall(),
                new FakeGeoIp(geo ?? ((ip, _) => Task.FromResult(GeoIpInfo.Unknown(ip)))),
                new FakeTimeProvider(Now),
                NullLogger<PublicApiGuard>.Instance);
        }

        [Fact]
        public async Task PortalSuspiciousAllowedRequestOpensTheWindowOnceAndRecordsNoToken()
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Portal(openSuspiciousWindow: true)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                new PublicApiGuardRequest
                {
                    AccessKind = PublicApiAccessKind.Portal,
                    MagMac = "aa-bb-cc-dd-ee-ff",
                    PlayToken = "secret-bearer-token",
                    PortalType = "stb",
                    PortalAction = "handshake",
                    RemoteAddress = "203.0.113.5",
                    UserAgent = "Mozilla/5.0"
                },
                TestContext.Current.CancellationToken);

            Assert.True(decision.Allowed);
            Assert.Equal(1, throttle.Calls);
            Assert.True(throttle.LastOpenWindow);
            Assert.Empty(recorder.Recorded);
        }

        [Fact]
        public async Task PortalRefusalFailureRowUsesMacNeverTheTokenizerBearer()
        {
            var throttle = new FakeThrottle(_ => PublicApiThrottleAction.Allowed);
            var recorder = new FakeRecorder();
            var guard = Build(
                new FakeEntries(),
                new FakeAccess(() => PublicApiAccessOutcome.Invalid(ApiRequestFailureReason.AuthFailed)),
                throttle,
                recorder);

            var decision = await guard.EvaluateAsync(
                new PublicApiGuardRequest
                {
                    AccessKind = PublicApiAccessKind.Portal,
                    MagMac = "AA:BB:CC:DD:EE:FF",
                    PlayToken = "secret-bearer-token",
                    PortalType = "stb",
                    PortalAction = "get_profile",
                    RemoteAddress = "203.0.113.5",
                    UserAgent = "Mozilla/5.0"
                },
                TestContext.Current.CancellationToken);

            Assert.False(decision.Allowed);
            Assert.Single(recorder.Recorded);
            Assert.Equal("AA:BB:CC:DD:EE:FF", recorder.Recorded[0].SubscriptionData);
            Assert.DoesNotContain("secret", recorder.Recorded[0].SubscriptionData);
        }

        private static PublicApiGuardRequest Request(
            string remote = "203.0.113.5",
            string? forwardedFor = null,
            string? playlistId = null,
            string? userAgent = null)
            => new()
            {
                AccessKind = PublicApiAccessKind.PlaylistId,
                PlaylistId = playlistId,
                RemoteAddress = remote,
                ForwardedFor = forwardedFor,
                UserAgent = userAgent
            };

        private static BlacklistEntry Entry(BlacklistType type, string value) => new()
        {
            Id = Guid.NewGuid(),
            Type = type,
            Value = value,
            BlockedAttempts = 0,
            IsAuto = false,
            CreatedAt = Now,
            UpdatedAt = Now
        };

        private sealed class FakeEntries : IBlacklistEntryRepository
        {
            public IReadOnlyList<BlacklistEntry> Active { get; init; } = [];

            public bool ThrowOnRead { get; init; }

            public int Incremented { get; private set; }

            public Task<BlacklistEntryPage> GetPageAsync(
                BlacklistType type,
                int page,
                int pageSize,
                string? search,
                BlacklistSortField sortBy,
                BlacklistSortOrder sortOrder,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<BlacklistEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<BlacklistEntry>> ListActiveAsync(
                DateTimeOffset now,
                CancellationToken cancellationToken = default)
                => ThrowOnRead
                    ? Task.FromException<IReadOnlyList<BlacklistEntry>>(new InvalidOperationException("down"))
                    : Task.FromResult(Active);

            public Task<IReadOnlyList<BlacklistEntry>> ListActiveIpEntriesAsync(
                DateTimeOffset now,
                CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<IReadOnlyList<BlacklistEntry>> ListIpEntriesAsync(
                CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<IReadOnlyList<BlacklistEntry>> ListExpiredAutoAsync(
                DateTimeOffset now,
                CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<IReadOnlyList<BlacklistEntry>> RemoveExpiredAsync(
                DateTimeOffset now,
                CancellationToken cancellationToken = default)
                => ThrowOnRead
                    ? Task.FromException<IReadOnlyList<BlacklistEntry>>(new InvalidOperationException("down"))
                    : Task.FromResult<IReadOnlyList<BlacklistEntry>>([]);

            public Task<BlacklistEntry?> FindByTypeValueAsync(
                BlacklistType type,
                string value,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> IsValueTakenAsync(
                BlacklistType type,
                string value,
                Guid? exceptEntry,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<Guid> AddAsync(
                BlacklistType type,
                BlacklistEntryWrite entry,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> UpdateAsync(
                Guid id,
                BlacklistEntryWrite entry,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> RemoveAllAsync(BlacklistType type, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task IncrementBlockedAttemptsAsync(
                Guid id,
                CancellationToken cancellationToken = default)
            {
                Incremented += 1;
                return Task.CompletedTask;
            }

            public Task<bool> RefreshExpiryAsync(
                Guid id,
                DateTimeOffset expiresAt,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> RefreshAutoExpiryByValueAsync(
                string value,
                DateTimeOffset expiresAt,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
        }

        private sealed class FakeAccess : IPublicApiAccessResolver
        {
            private readonly Func<PublicApiAccessOutcome> _outcome;

            public FakeAccess(Func<PublicApiAccessOutcome> outcome) => _outcome = outcome;

            public int Calls { get; private set; }

            public Task<PublicApiAccessOutcome> ResolveAsync(
                PublicApiGuardRequest request,
                string clientAddress,
                CancellationToken cancellationToken = default)
            {
                Calls += 1;
                return Task.FromResult(_outcome());
            }
        }

        private sealed class FakeThrottle : IPublicApiThrottleService
        {
            private readonly Func<bool, PublicApiThrottleAction> _answer;

            public FakeThrottle(Func<bool, PublicApiThrottleAction> answer) => _answer = answer;

            public int Calls { get; private set; }

            public bool LastOpenWindow { get; private set; }

            public Task<PublicApiThrottleAction> ObserveAsync(
                string clientAddress,
                bool openWindow,
                CancellationToken cancellationToken = default)
            {
                Calls += 1;
                LastOpenWindow = openWindow;
                return Task.FromResult(_answer(openWindow));
            }
        }

        private sealed class FakeRecorder : IApiRequestFailureRecorder
        {
            public List<RecordApiRequestFailure> Recorded { get; } = [];

            public Task RecordAsync(
                RecordApiRequestFailure failure,
                CancellationToken cancellationToken = default)
            {
                Recorded.Add(failure);
                return Task.CompletedTask;
            }
        }

        private sealed class FakeFirewall : IPublicApiFirewallService
        {
            public Task ReconcileAsync(CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }

        private sealed class FakeGeoIp : IGeoIpResolver
        {
            private readonly Func<string?, CancellationToken, Task<GeoIpInfo>> _resolve;

            public FakeGeoIp(Func<string?, CancellationToken, Task<GeoIpInfo>> resolve)
                => _resolve = resolve;

            public Task<GeoIpInfo> ResolveAsync(
                string? clientAddress,
                CancellationToken cancellationToken = default)
                => _resolve(clientAddress, cancellationToken);
        }
    }
}
