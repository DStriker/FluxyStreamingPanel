using Fluxy.Application.Requests.Services;
using Fluxy.Core.GeoIp.Interfaces;
using Fluxy.Core.GeoIp.ReadModels;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Requests.Commands;
using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Repositories;
using Fluxy.Core.Requests.Utils;
using Microsoft.Extensions.Logging.Abstractions;

namespace Fluxy.UnitTests.Requests
{
    /// <summary>
    /// The best-effort failure recorder: resolves and stores the network snapshot, truncates to
    /// the column widths, and never throws out of a failed write.
    /// </summary>
    public sealed class ApiRequestFailureRecorderTests
    {
        [Fact]
        public async Task RowsCarryTheGeoIpSnapshotAndTruncatedText()
        {
            var repository = new FakeRepository();
            var unit = new FakeUnitOfWork();
            var recorder = new ApiRequestFailureRecorder(
                repository,
                unit,
                new FakeGeoIp(new GeoIpInfo
                {
                    CountryCode = "DE",
                    Organization = new string('o', 300)
                }),
                NullLogger<ApiRequestFailureRecorder>.Instance);

            await recorder.RecordAsync(
                new RecordApiRequestFailure
                {
                    Ip = "203.0.113.5",
                    SubscriptionData = new string('s', 600),
                    Reason = ApiRequestFailureReason.CountryRestricted,
                    Description = new string('d', 1200)
                },
                TestContext.Current.CancellationToken);

            var row = Assert.Single(repository.Rows);
            Assert.Equal(ApiRequestFailureReason.CountryRestricted, row.Reason);
            Assert.Equal("203.0.113.5", row.Ip);
            Assert.Equal("DE", row.CountryCode);
            Assert.Equal(ApiRequestFailureListLimits.IspMaxLength, row.Isp!.Length);
            Assert.Equal(ApiRequestFailureListLimits.SubscriptionDataMaxLength, row.SubscriptionData!.Length);
            Assert.Equal(ApiRequestFailureListLimits.DescriptionMaxLength, row.Description.Length);
            Assert.Equal(1, unit.Saves);
        }

        [Fact]
        public async Task UnknownGeoIpStoresNullNetworkFacts()
        {
            var repository = new FakeRepository();
            var recorder = new ApiRequestFailureRecorder(
                repository,
                new FakeUnitOfWork(),
                new FakeGeoIp(GeoIpInfo.Unknown("203.0.113.5")),
                NullLogger<ApiRequestFailureRecorder>.Instance);

            await recorder.RecordAsync(
                new RecordApiRequestFailure
                {
                    Ip = "203.0.113.5",
                    Reason = ApiRequestFailureReason.Blacklisted,
                    Description = "Blacklisted."
                },
                TestContext.Current.CancellationToken);

            var row = Assert.Single(repository.Rows);
            Assert.Null(row.CountryCode);
            Assert.Null(row.Isp);
        }

        [Fact]
        public async Task AWriteFailureIsSwallowedAndNeverTurnsTheRefusalIntoA500()
        {
            var recorder = new ApiRequestFailureRecorder(
                new FakeRepository { Throw = true },
                new FakeUnitOfWork(),
                new FakeGeoIp(GeoIpInfo.Unknown("203.0.113.5")),
                NullLogger<ApiRequestFailureRecorder>.Instance);

            await recorder.RecordAsync(
                new RecordApiRequestFailure
                {
                    Ip = "203.0.113.5",
                    Reason = ApiRequestFailureReason.Blacklisted,
                    Description = "Blacklisted."
                },
                TestContext.Current.CancellationToken);
        }

        private sealed class FakeRepository : IApiRequestFailureRepository
        {
            public bool Throw { get; init; }

            public List<NewApiRequestFailure> Rows { get; } = [];

            public Task<Fluxy.Core.Requests.ReadModels.ApiRequestFailurePage> GetPageAsync(
                int page, int pageSize, string? search,
                IReadOnlyList<ApiRequestFailureReason>? reasons,
                string? ip, string? countryCode, string? isp,
                DateTimeOffset? dateFrom, DateTimeOffset? dateTo,
                Fluxy.Core.Requests.Enums.ApiRequestFailureSortField sortBy,
                Fluxy.Core.Requests.Enums.ApiRequestFailureSortOrder sortOrder,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> ClearAllAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> AddRangeAsync(
                IReadOnlyList<NewApiRequestFailure> failures,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task AddAsync(NewApiRequestFailure failure, CancellationToken cancellationToken = default)
            {
                if (Throw)
                {
                    throw new InvalidOperationException("database down");
                }

                Rows.Add(failure);
                return Task.CompletedTask;
            }

            public Task<int> CountAsync(CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
        }

        private sealed class FakeUnitOfWork : IUnitOfWork
        {
            public int Saves { get; private set; }

            public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                Saves += 1;
                return Task.CompletedTask;
            }

            public Task<T> ExecuteInTransactionAsync<T>(
                Func<CancellationToken, Task<T>> work,
                CancellationToken cancellationToken = default)
                => work(cancellationToken);
        }

        private sealed class FakeGeoIp : IGeoIpResolver
        {
            private readonly GeoIpInfo _info;

            public FakeGeoIp(GeoIpInfo info) => _info = info;

            public Task<GeoIpInfo> ResolveAsync(
                string? clientAddress,
                CancellationToken cancellationToken = default)
                => Task.FromResult(_info);
        }
    }
}
