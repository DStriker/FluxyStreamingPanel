using Fluxy.Application.Streaming.Services;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.GeoIp.ReadModels;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Servers.Utils;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Models;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.UnitTests.PublicAccess;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Streaming
{
    /// <summary>
    /// Connection open/limit/cleanup decisions and reset ownership/cancellation in the
    /// application services, with in-memory collaborators.
    /// </summary>
    public sealed class RelayConnectionAndResetServiceTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);

        private static readonly Guid SubscriptionId =
            Guid.Parse("11111111-1111-1111-1111-111111111111");

        private static readonly Guid OtherSubscriptionId =
            Guid.Parse("22222222-2222-2222-2222-222222222222");

        [Fact]
        public async Task LimitRefusalInsertsNoRowAndRegistersNothing()
        {
            var logs = new FakeConnectionLogs();
            logs.AddLive(SubscriptionId, ConnectionStreamKind.VideoStream, Guid.NewGuid());
            logs.AddLive(SubscriptionId, ConnectionStreamKind.Vod, Guid.NewGuid());
            var registry = new ActiveRelayRegistry();
            var service = BuildConnectionService(logs, registry, out _);

            var attempt = await service.TryOpenAsync(
                Request(maxConnections: 2),
                TestContext.Current.CancellationToken);

            Assert.False(attempt.Opened);
            Assert.Equal(ApiRequestFailureReason.TooManyConnections, attempt.FailureReason);
            Assert.Empty(logs.Added);
            Assert.Equal(1, logs.LockCalls);
            Assert.Equal(0, registry.CancelAllForSubscription(SubscriptionId));
        }

        [Fact]
        public async Task OpenWritesMainServerAndNetworkSnapshotAndRegistersBeforeCommit()
        {
            var logs = new FakeConnectionLogs();
            var registry = new ActiveRelayRegistry();
            var service = BuildConnectionService(
                logs,
                registry,
                out var time,
                country: "DE",
                organization: "Provider A");

            var attempt = await service.TryOpenAsync(
                Request(maxConnections: 1, ip: " 203.0.113.5 ", userAgent: "Player/1.0 "),
                TestContext.Current.CancellationToken);

            Assert.True(attempt.Opened);
            var added = Assert.Single(logs.Added);
            Assert.Equal(SubscriptionId, added.SubscriptionId);
            Assert.Equal(ConnectionStreamKind.Vod, added.StreamKind);
            Assert.Equal(MainServer.Id, added.ServerId);
            Assert.Equal("203.0.113.5", added.Ip);
            Assert.Equal("Player/1.0", added.UserAgent);
            Assert.Equal("DE", added.CountryCode);
            Assert.Equal("Provider A", added.Isp);
            Assert.Equal(Now, added.StartedAt);
            Assert.Null(added.EndedAt);
            Assert.Equal(1, logs.LockCalls);

            // Registered before commit: a reset can observe and cancel it immediately.
            var linked = registry.LinkedToken(attempt.ConnectionId!.Value, CancellationToken.None);
            Assert.False(linked.IsCancellationRequested);

            time.Advance(TimeSpan.FromSeconds(5));
            await service.CompleteAsync(attempt.ConnectionId.Value, CancellationToken.None);

            var ended = logs.Rows.Single(row => row.Id == attempt.ConnectionId.Value);
            Assert.NotNull(ended.EndedAt);
            Assert.Equal(Now.AddSeconds(5), ended.EndedAt);
            Assert.Equal(0, registry.CancelAllForSubscription(SubscriptionId));
        }

        [Fact]
        public async Task UnlimitedCeilingAdmitsDespiteManyLiveRows()
        {
            var logs = new FakeConnectionLogs();
            for (var index = 0; index < 50; index++)
            {
                logs.AddLive(SubscriptionId, ConnectionStreamKind.VideoStream, Guid.NewGuid());
            }

            var registry = new ActiveRelayRegistry();
            var service = BuildConnectionService(logs, registry, out _);

            var attempt = await service.TryOpenAsync(
                Request(maxConnections: null),
                TestContext.Current.CancellationToken);

            Assert.True(attempt.Opened);
            Assert.Single(logs.Added);
        }

        [Fact]
        public async Task FailedSaveUnregistersTheRegistryEntry()
        {
            var logs = new FakeConnectionLogs();
            var registry = new ActiveRelayRegistry();
            var unitOfWork = new FakeUnitOfWork { FailOnSave = true };
            var service = BuildConnectionService(logs, registry, unitOfWork, out _);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.TryOpenAsync(Request(maxConnections: 1), TestContext.Current.CancellationToken));

            // Unregister removed the entry, so no presubscription entry remains for reset to find.
            Assert.Equal(0, registry.CancelAllForSubscription(SubscriptionId));
        }

        [Fact]
        public async Task ResetNarrowsOwnershipCancelsInProcessRelaysAndStampsLiveRowsOnce()
        {
            var logs = new FakeConnectionLogs();
            var firstLive = logs.AddLive(SubscriptionId, ConnectionStreamKind.VideoStream, Guid.NewGuid());
            var secondLive = logs.AddLive(SubscriptionId, ConnectionStreamKind.Series, Guid.NewGuid());
            var endedRow = logs.AddEnded(SubscriptionId, ConnectionStreamKind.AudioStream, Guid.NewGuid());
            var otherLive = logs.AddLive(OtherSubscriptionId, ConnectionStreamKind.VideoStream, Guid.NewGuid());

            var subscriptions = new FakeSubscriptionRepository
            {
                Detail = Detail(SubscriptionId, ownerId: Guid.NewGuid(), resellerId: Guid.NewGuid())
            };
            var registry = new ActiveRelayRegistry();
            Assert.True(registry.TryRegister(firstLive, SubscriptionId, Guid.NewGuid(), ConnectionStreamKind.VideoStream, out var firstToken));
            Assert.True(registry.TryRegister(secondLive, SubscriptionId, Guid.NewGuid(), ConnectionStreamKind.Series, out var secondToken));
            Assert.True(registry.TryRegister(otherLive, OtherSubscriptionId, Guid.NewGuid(), ConnectionStreamKind.VideoStream, out var otherToken));

            var reset = BuildResetService(logs, subscriptions, registry, out _);

            var foreignReseller = await reset.ResetAsync(
                SubscriptionId,
                resellerId: Guid.NewGuid(),
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(foreignReseller.Found);
            Assert.Equal(0, logs.LockCalls);
            Assert.False(firstToken.IsCancellationRequested);

            var foreignOwner = await reset.ResetAsync(
                SubscriptionId,
                ownerId: Guid.NewGuid(),
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(foreignOwner.Found);
            Assert.Equal(0, logs.LockCalls);

            var missing = await reset.ResetAsync(
                Guid.NewGuid(),
                cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(missing.Found);

            var outcome = await reset.ResetAsync(
                SubscriptionId,
                resellerId: subscriptions.Detail!.ResellerId,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(outcome.Found);
            Assert.Equal(2, outcome.ResetCount);
            Assert.Equal(1, logs.LockCalls);
            Assert.True(firstToken.IsCancellationRequested);
            Assert.True(secondToken.IsCancellationRequested);
            Assert.False(otherToken.IsCancellationRequested);
            Assert.NotNull(logs.Rows.Single(row => row.Id == firstLive).EndedAt);
            Assert.NotNull(logs.Rows.Single(row => row.Id == secondLive).EndedAt);
            Assert.NotNull(logs.Rows.Single(row => row.Id == endedRow).EndedAt);
            Assert.Null(logs.Rows.Single(row => row.Id == otherLive).EndedAt);

            var secondReset = await reset.ResetAsync(
                SubscriptionId,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(secondReset.Found);
            Assert.Equal(0, secondReset.ResetCount);
        }

        [Fact]
        public async Task ResetCountUsesRowsActuallyStampedWhenCleanupFinishesOneFirst()
        {
            var logs = new FakeConnectionLogs();
            var cleanedByRelay = logs.AddLive(SubscriptionId, ConnectionStreamKind.VideoStream, Guid.NewGuid());
            var endedByReset = logs.AddLive(SubscriptionId, ConnectionStreamKind.Series, Guid.NewGuid());
            var subscriptions = new FakeSubscriptionRepository
            {
                Detail = Detail(SubscriptionId, ownerId: Guid.NewGuid(), resellerId: Guid.NewGuid())
            };
            var registry = new ActiveRelayRegistry();
            Assert.True(registry.TryRegister(cleanedByRelay, SubscriptionId, Guid.NewGuid(), ConnectionStreamKind.VideoStream, out _));
            Assert.True(registry.TryRegister(endedByReset, SubscriptionId, Guid.NewGuid(), ConnectionStreamKind.Series, out _));
            var cleanupAt = Now.AddSeconds(-1);

            // Simulate the relay cleanup path (which does not take the subscription lock) stamping
            // one row after reset locks and before EndAllLive runs. The reset's reported count must
            // be the rows its update actually stamped, not a stale pre-count.
            logs.BeforeEndAll = () => logs.StampEnded(cleanedByRelay, cleanupAt);
            var reset = BuildResetService(logs, subscriptions, registry, out _);

            var outcome = await reset.ResetAsync(
                SubscriptionId,
                resellerId: subscriptions.Detail!.ResellerId,
                cancellationToken: TestContext.Current.CancellationToken);

            Assert.True(outcome.Found);
            Assert.Equal(1, outcome.ResetCount);
            Assert.Equal(cleanupAt, logs.Rows.Single(row => row.Id == cleanedByRelay).EndedAt);
            Assert.Equal(Now, logs.Rows.Single(row => row.Id == endedByReset).EndedAt);
        }

        private static RelayConnectionService BuildConnectionService(
            FakeConnectionLogs logs,
            IActiveRelayRegistry registry,
            out FakeTimeProvider time,
            string country = "DE",
            string organization = "Provider A")
            => BuildConnectionService(logs, registry, new FakeUnitOfWork(), out time, country, organization);

        private static RelayConnectionService BuildConnectionService(
            FakeConnectionLogs logs,
            IActiveRelayRegistry registry,
            FakeUnitOfWork unitOfWork,
            out FakeTimeProvider time,
            string country = "DE",
            string organization = "Provider A")
        {
            time = new FakeTimeProvider(Now);

            return new RelayConnectionService(
                unitOfWork,
                logs,
                registry,
                new FakeGeoIp(country, organization),
                time,
                NullLogger<RelayConnectionService>.Instance);
        }

        private static SubscriptionConnectionResetService BuildResetService(
            FakeConnectionLogs logs,
            FakeSubscriptionRepository subscriptions,
            IActiveRelayRegistry registry,
            out FakeTimeProvider time)
        {
            time = new FakeTimeProvider(Now);

            return new SubscriptionConnectionResetService(
                subscriptions,
                logs,
                registry,
                new FakeUnitOfWork(),
                time);
        }

        private static RelayConnectionRequest Request(
            int? maxConnections,
            string? ip = "203.0.113.5",
            string? userAgent = "Player/1.0")
            => new()
            {
                SubscriptionId = SubscriptionId,
                StreamKind = ConnectionStreamKind.Vod,
                StreamId = Guid.NewGuid(),
                Ip = ip ?? string.Empty,
                UserAgent = userAgent,
                MaxConnections = maxConnections
            };

        private static SubscriptionDetail Detail(Guid id, Guid ownerId, Guid? resellerId) => new()
        {
            Id = id,
            UserId = ownerId,
            Username = "owner",
            ResellerId = resellerId,
            Status = SubscriptionStatus.Active,
            IsRestreamer = false,
            IpWhitelist = [],
            UserAgentWhitelist = [],
            IsIspLock = false,
            IsCountryLock = false,
            IsTrial = false,
            OutputFormats = SubscriptionOutputFormat.MpegTs,
            IsStbLock = false,
            BouquetIds = [],
            CreatedAt = Now.AddDays(-1)
        };

        private sealed class FakeUnitOfWork : IUnitOfWork
        {
            public bool FailOnSave { get; set; }

            public int SaveCalls { get; private set; }

            public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                SaveCalls++;

                return FailOnSave
                    ? Task.FromException(new InvalidOperationException("forced save failure"))
                    : Task.CompletedTask;
            }

            public Task<T> ExecuteInTransactionAsync<T>(
                Func<CancellationToken, Task<T>> work,
                CancellationToken cancellationToken = default)
                => work(cancellationToken);
        }

        private sealed class FakeGeoIp : IGeoIpResolver
        {
            private readonly string _country;
            private readonly string _organization;

            public FakeGeoIp(string country, string organization)
            {
                _country = country;
                _organization = organization;
            }

            public Task<GeoIpInfo> ResolveAsync(
                string? clientAddress,
                CancellationToken cancellationToken = default)
                => Task.FromResult(new GeoIpInfo
                {
                    Ip = clientAddress,
                    CountryCode = _country,
                    Organization = _organization
                });
        }

        private sealed class FakeConnectionLogs : IConnectionLogRepository
        {
            public List<ConnectionLogRow> Rows { get; } = [];

            public List<NewConnectionLog> Added { get; } = [];

            public int LockCalls { get; private set; }

            public Action? BeforeEndAll { get; set; }

            public void StampEnded(Guid id, DateTimeOffset endedAt)
            {
                var row = Rows.Single(candidate => candidate.Id == id && candidate.EndedAt is null);
                row.EndedAt = endedAt;
            }

            public Guid AddLive(Guid subscriptionId, ConnectionStreamKind kind, Guid streamId)
            {
                var id = Guid.NewGuid();
                Rows.Add(new ConnectionLogRow(
                    id,
                    subscriptionId,
                    kind,
                    streamId,
                    "203.0.113.5",
                    "Player/1.0",
                    "DE",
                    "Provider",
                    MainServer.Id,
                    Now.AddMinutes(-1),
                    null));
                return id;
            }

            public Guid AddEnded(Guid subscriptionId, ConnectionStreamKind kind, Guid streamId)
            {
                var id = Guid.NewGuid();
                Rows.Add(new ConnectionLogRow(
                    id,
                    subscriptionId,
                    kind,
                    streamId,
                    "203.0.113.5",
                    "Player/1.0",
                    "DE",
                    "Provider",
                    MainServer.Id,
                    Now.AddMinutes(-5),
                    Now.AddMinutes(-4)));
                return id;
            }

            public Task<Guid> AddAsync(NewConnectionLog log, CancellationToken cancellationToken = default)
            {
                var id = Guid.NewGuid();
                Added.Add(log);
                Rows.Add(new ConnectionLogRow(
                    id,
                    log.SubscriptionId,
                    log.StreamKind,
                    log.StreamId,
                    log.Ip,
                    log.UserAgent,
                    log.CountryCode,
                    log.Isp,
                    log.ServerId,
                    log.StartedAt,
                    log.EndedAt));
                return Task.FromResult(id);
            }

            public Task<int> CountLiveForSubscriptionAsync(
                Guid subscriptionId,
                CancellationToken cancellationToken = default)
                => Task.FromResult(Rows.Count(row =>
                    row.SubscriptionId == subscriptionId && row.EndedAt is null));

            public Task LockSubscriptionForUpdateAsync(
                Guid subscriptionId,
                CancellationToken cancellationToken = default)
            {
                LockCalls++;
                return Task.CompletedTask;
            }

            public Task<int> EndConnectionAsync(
                Guid connectionId,
                DateTimeOffset endedAt,
                CancellationToken cancellationToken = default)
            {
                var row = Rows.FirstOrDefault(candidate =>
                    candidate.Id == connectionId && candidate.EndedAt is null);

                if (row is null)
                {
                    return Task.FromResult(0);
                }

                row.EndedAt = endedAt;
                return Task.FromResult(1);
            }

            public Task<int> EndAllLiveForSubscriptionAsync(
                Guid subscriptionId,
                DateTimeOffset endedAt,
                CancellationToken cancellationToken = default)
            {
                BeforeEndAll?.Invoke();
                var rows = Rows.Where(row =>
                    row.SubscriptionId == subscriptionId && row.EndedAt is null).ToList();

                foreach (var row in rows)
                {
                    row.EndedAt = endedAt;
                }

                return Task.FromResult(rows.Count);
            }

            public Task<int> EndAllLiveForStreamAsync(
                ConnectionStreamKind kind,
                Guid streamId,
                DateTimeOffset endedAt,
                CancellationToken cancellationToken = default)
            {
                var rows = Rows.Where(row =>
                    row.StreamKind == kind && row.StreamId == streamId && row.EndedAt is null).ToList();

                foreach (var row in rows)
                {
                    row.EndedAt = endedAt;
                }

                return Task.FromResult(rows.Count);
            }

            public Task<ConnectionLogPage> GetPageAsync(
                int page,
                int pageSize,
                string? search,
                ConnectionStreamKind streamKind,
                bool liveOnly,
                Guid? subscriptionId,
                Guid? ownerId,
                Guid? streamId,
                Guid? serverId,
                string? ip,
                string? countryCode,
                string? isp,
                string? userAgent,
                DateTimeOffset? startedFrom,
                DateTimeOffset? startedTo,
                ConnectionLogSortField sortBy,
                ConnectionLogSortOrder sortOrder,
                CancellationToken cancellationToken = default,
                Guid? resellerId = null)
                => throw new NotSupportedException();

            public Task<int> ClearAllAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> AddRangeAsync(
                IReadOnlyList<NewConnectionLog> logs,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> CountAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<ConnectionLogServerCountRow>> ReadLiveServerCountsAsync(
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<ResellerConnectionCountRow> CountLiveForResellerAsync(
                Guid resellerId,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> CountLiveUsersAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> CountLiveForOwnerAsync(
                Guid ownerId,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<ClientRecentConnectionItem>> ReadRecentForOwnerAsync(
                Guid ownerId,
                int limit,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
        }

        private sealed class ConnectionLogRow
        {
            public ConnectionLogRow(
                Guid id,
                Guid subscriptionId,
                ConnectionStreamKind streamKind,
                Guid streamId,
                string ip,
                string? userAgent,
                string? countryCode,
                string? isp,
                Guid? serverId,
                DateTimeOffset startedAt,
                DateTimeOffset? endedAt)
            {
                Id = id;
                SubscriptionId = subscriptionId;
                StreamKind = streamKind;
                StreamId = streamId;
                Ip = ip;
                UserAgent = userAgent;
                CountryCode = countryCode;
                Isp = isp;
                ServerId = serverId;
                StartedAt = startedAt;
                EndedAt = endedAt;
            }

            public Guid Id { get; }

            public Guid SubscriptionId { get; }

            public ConnectionStreamKind StreamKind { get; }

            public Guid StreamId { get; }

            public string Ip { get; }

            public string? UserAgent { get; }

            public string? CountryCode { get; }

            public string? Isp { get; }

            public Guid? ServerId { get; }

            public DateTimeOffset StartedAt { get; }

            public DateTimeOffset? EndedAt { get; set; }
        }
    }
}
