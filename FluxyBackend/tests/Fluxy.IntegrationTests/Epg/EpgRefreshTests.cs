using Fluxy.Application.Epg.Services;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streams.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Infrastructure.Fakes;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Epg
{
    /// <summary>
    /// The refresh sweep through the real composition root and PostgreSQL, with the fake source
    /// fetcher declaring the feed bytes: snapshot replacement, failed-source retention, the
    /// prune for every source and the deterministic clock.
    /// </summary>
    public sealed class EpgRefreshTests : IntegrationTestBase
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 25, 4, 0, 0, TimeSpan.Zero);

        public EpgRefreshTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task ADueSourceIsRefreshedReplacedAndPrunedWithTheSweepInstant()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Fixture.Clock.AdjustTime(Now);

            const string url = "https://epg-refresh-a.test/guide.xml";
            Guid sourceId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Refresh source",
                    url,
                    daysKeep: 2,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Refresh channel",
                    sourceId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            var oldRefresh = new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(
                sourceId,
                [Programme(sourceId, "channel", "Old", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero))],
                oldRefresh,
                cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceId, "old-raw", cancellationToken);
            }

            var xml =
                "<tv>" +
                "<programme start=\"20261220000000\" stop=\"20261220060000\" channel=\"channel\">" +
                "<title>Stale</title></programme>" +
                "<programme start=\"20261226000000\" stop=\"20261226020000\" channel=\"channel\">" +
                "<title>Fresh</title></programme>" +
                "<programme start=\"20261226000000\" stop=\"20261226010000\" channel=\"channel\">" +
                "<title>   </title></programme>" +
                "<programme start=\"20261226000000\" stop=\"20261226020000\" channel=\"unused\">" +
                "<title>Ignored</title></programme>" +
                "</tv>";

            Fixture.Factory.EpgFetcher.SetOutcome(url, FakeEpgSourceFetcher.SucceededWith(xml));

            var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
            var summary = await service.RefreshDueAsync(cancellationToken);

            Assert.Equal(1, summary.SourcesConsidered);
            Assert.Equal(1, summary.SourcesDue);
            Assert.Equal(1, summary.SourcesRefreshed);
            Assert.Equal(0, summary.SourcesFailed);
            Assert.Equal(2, summary.ProgrammesStored);
            Assert.Equal(1, summary.ProgrammesSkipped);
            Assert.Equal(1, summary.ProgrammesIgnored);
            Assert.Equal(1, summary.RowsPruned);

            Assert.Equal(new[] { url }, Fixture.Factory.EpgFetcher.Calls);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceId,
                    cancellationToken);

                Assert.Null(columns.RawData);
                Assert.Equal(Now, columns.LastEpgUpdatedAt);
                Assert.Equal(1, await TestDataSeeder.CountEpgDataAsync(connection, sourceId, cancellationToken));
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var rows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceId, ChannelId = "channel" }],
                cancellationToken);

            Assert.Equal("Fresh", Assert.Single(rows).Title);
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceId, ChannelId = "unused" }],
                cancellationToken));
        }

        [Fact]
        public async Task UsedPairsAreExactPerSourceAndDuplicateStreamsDoNotDuplicateRows()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Fixture.Clock.AdjustTime(Now);

            const string sourceAUrl = "https://epg-refresh-pairs-a.test/guide.xml";
            const string sourceBUrl = "https://epg-refresh-pairs-b.test/guide.xml";
            Guid sourceA;
            Guid sourceB;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                sourceA = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Pairs A",
                    sourceAUrl,
                    cancellationToken: cancellationToken);
                sourceB = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Pairs B",
                    sourceBUrl,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Pairs A shared",
                    sourceA,
                    "shared",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Pairs A shared duplicate",
                    sourceA,
                    "shared",
                    VideoStreamStatus.Stopped,
                    cancellationToken: cancellationToken);
            }

            Fixture.Factory.EpgFetcher.SetOutcome(
                sourceAUrl,
                FakeEpgSourceFetcher.SucceededWith(
                    "<tv><programme start=\"20261226000000\" stop=\"20261226020000\" " +
                    "channel=\"shared\"><title>A used</title></programme></tv>"));
            Fixture.Factory.EpgFetcher.SetOutcome(
                sourceBUrl,
                FakeEpgSourceFetcher.SucceededWith(
                    "<tv><programme start=\"20261226000000\" stop=\"20261226020000\" " +
                    "channel=\"shared\"><title>B ignored</title></programme></tv>"));

            var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
            var summary = await service.RefreshDueAsync(cancellationToken);

            Assert.Equal(2, summary.SourcesRefreshed);
            Assert.Equal(1, summary.ProgrammesStored);
            Assert.Equal(0, summary.ProgrammesSkipped);
            Assert.Equal(1, summary.ProgrammesIgnored);
            Assert.Equal(0, summary.RowsPruned);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                Assert.Equal(1, await TestDataSeeder.CountEpgDataAsync(connection, sourceA, cancellationToken));
                Assert.Equal(0, await TestDataSeeder.CountEpgDataAsync(connection, sourceB, cancellationToken));

                var columnsA = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);
                var columnsB = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceB,
                    cancellationToken);

                Assert.Null(columnsA.RawData);
                Assert.Null(columnsB.RawData);
                Assert.Equal(Now, columnsA.LastEpgUpdatedAt);
                Assert.Equal(Now, columnsB.LastEpgUpdatedAt);
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            Assert.Equal(
                "A used",
                Assert.Single(await repository.ListProgrammesAsync(
                    [new EpgGuideMapping { SourceId = sourceA, ChannelId = "shared" }],
                    cancellationToken)).Title);
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceB, ChannelId = "shared" }],
                cancellationToken));
        }

        [Fact]
        public async Task AFailedSourceKeepsItsSnapshotAndTimestampWhileAnotherRefreshesAndPruneStillRuns()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Fixture.Clock.AdjustTime(Now);

            const string failedUrl = "https://epg-refresh-failed.test/guide.xml";
            const string healthyUrl = "https://epg-refresh-healthy.test/guide.xml";
            Guid failedId;
            Guid healthyId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                failedId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Failed source",
                    failedUrl,
                    daysKeep: 1,
                    cancellationToken: cancellationToken);

                healthyId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Healthy source",
                    healthyUrl,
                    daysKeep: 7,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Failed channel",
                    failedId,
                    "channel",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Healthy channel",
                    healthyId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            var oldRefresh = new DateTimeOffset(2026, 12, 24, 3, 10, 0, TimeSpan.Zero);

            await ReplaceAsync(
                failedId,
                [
                    Programme(failedId, "channel", "Old stale", new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)),
                    Programme(failedId, "channel", "Old live", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero)),
                    Programme(failedId, "unused", "Old unused", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero))
                ],
                oldRefresh,
                cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, failedId, "failed-old-raw", cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, healthyId, "healthy-old-raw", cancellationToken);
            }

            Fixture.Factory.EpgFetcher.SetOutcome(
                failedUrl,
                FakeEpgSourceFetcher.FailedWith(EpgRefreshFailure.HttpFailure));

            var healthyXml =
                "<tv><programme start=\"20261226000000\" stop=\"20261226020000\" channel=\"channel\">" +
                "<title>Healthy new</title></programme></tv>";
            Fixture.Factory.EpgFetcher.SetOutcome(
                healthyUrl,
                FakeEpgSourceFetcher.SucceededWith(healthyXml));

            var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
            var summary = await service.RefreshDueAsync(cancellationToken);

            Assert.Equal(2, summary.SourcesConsidered);
            Assert.Equal(2, summary.SourcesDue);
            Assert.Equal(1, summary.SourcesRefreshed);
            Assert.Equal(1, summary.SourcesFailed);
            Assert.Equal(1, summary.ProgrammesStored);
            Assert.Equal(0, summary.ProgrammesSkipped);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(2, summary.RowsPruned);

            Assert.Contains(failedUrl, Fixture.Factory.EpgFetcher.Calls);
            Assert.Contains(healthyUrl, Fixture.Factory.EpgFetcher.Calls);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var failedColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    failedId,
                    cancellationToken);

                Assert.Null(failedColumns.RawData);
                Assert.Equal(oldRefresh, failedColumns.LastEpgUpdatedAt);
                Assert.Equal(1, await TestDataSeeder.CountEpgDataAsync(connection, failedId, cancellationToken));

                var healthyColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    healthyId,
                    cancellationToken);

                Assert.Null(healthyColumns.RawData);
                Assert.Equal(Now, healthyColumns.LastEpgUpdatedAt);
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var failedRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = failedId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("Old live", Assert.Single(failedRows).Title);
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = failedId, ChannelId = "unused" }],
                cancellationToken));

            var healthyRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = healthyId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("Healthy new", Assert.Single(healthyRows).Title);
        }

        [Fact]
        public async Task ANonDueSourceIsNotFetchedButItsStaleRowsAreStillPruned()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Fixture.Clock.AdjustTime(Now);

            const string url = "https://epg-refresh-not-due.test/guide.xml";
            Guid sourceId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                sourceId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Already refreshed",
                    url,
                    daysKeep: 1,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Not due channel",
                    sourceId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            var lastRefresh = new DateTimeOffset(2026, 12, 25, 3, 30, 0, TimeSpan.Zero);

            await ReplaceAsync(
                sourceId,
                [
                    Programme(sourceId, "channel", "Stale old", new DateTimeOffset(2026, 12, 20, 0, 0, 0, TimeSpan.Zero)),
                    Programme(sourceId, "channel", "Live old", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero)),
                    Programme(sourceId, "unused", "Unused old", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero))
                ],
                lastRefresh,
                cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceId, "not-due-raw", cancellationToken);
            }

            var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
            var summary = await service.RefreshDueAsync(cancellationToken);

            Assert.Equal(1, summary.SourcesConsidered);
            Assert.Equal(0, summary.SourcesDue);
            Assert.Equal(0, summary.SourcesRefreshed);
            Assert.Equal(0, summary.SourcesFailed);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(2, summary.RowsPruned);
            Assert.Empty(Fixture.Factory.EpgFetcher.Calls);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceId,
                    cancellationToken);

                Assert.Null(columns.RawData);
                Assert.Equal(lastRefresh, columns.LastEpgUpdatedAt);
                Assert.Equal(1, await TestDataSeeder.CountEpgDataAsync(connection, sourceId, cancellationToken));
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var rows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceId, ChannelId = "channel" }],
                cancellationToken);

            Assert.Equal("Live old", Assert.Single(rows).Title);
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceId, ChannelId = "unused" }],
                cancellationToken));
        }

        [Fact]
        public async Task APersistenceFailureOnOneSourceDoesNotPoisonTheNextSourcesSave()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Fixture.Clock.AdjustTime(Now);

            const string failedUrl = "https://epg-refresh-persist-failed.test/guide.xml";
            const string healthyUrl = "https://epg-refresh-persist-healthy.test/guide.xml";
            Guid failedId;
            Guid healthyId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                failedId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Persist failed source",
                    failedUrl,
                    daysKeep: 7,
                    cancellationToken: cancellationToken);

                healthyId = await TestDataSeeder.CreateEpgSourceAsync(
                    scope.ServiceProvider,
                    "Persist healthy source",
                    healthyUrl,
                    daysKeep: 7,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Persist failed channel",
                    failedId,
                    "channel",
                    cancellationToken: cancellationToken);
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    scope.ServiceProvider,
                    "Persist healthy channel",
                    healthyId,
                    "channel",
                    cancellationToken: cancellationToken);
            }

            var oldRefresh = new DateTimeOffset(2026, 12, 24, 3, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(
                failedId,
                [Programme(failedId, "channel", "Old A", new DateTimeOffset(2026, 12, 26, 0, 0, 0, TimeSpan.Zero))],
                oldRefresh,
                cancellationToken);

            var failedXml =
                "<tv><programme start=\"20261226000000\" stop=\"20261226010000\" channel=\"channel\">" +
                "<title>BOOM</title></programme></tv>";
            var healthyXml =
                "<tv><programme start=\"20261226000000\" stop=\"20261226010000\" channel=\"channel\">" +
                "<title>B committed</title></programme></tv>";

            Fixture.Factory.EpgFetcher.SetOutcome(failedUrl, FakeEpgSourceFetcher.SucceededWith(failedXml));
            Fixture.Factory.EpgFetcher.SetOutcome(healthyUrl, FakeEpgSourceFetcher.SucceededWith(healthyXml));

            (string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt) before;

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, failedId, "old-a-raw", cancellationToken);
                before = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    failedId,
                    cancellationToken);

                await TestDataSeeder.InstallEpgDataFailureTriggerAsync(
                    connection,
                    "epg_sweep_persist_failure_test",
                    "BOOM",
                    cancellationToken);
            }

            Fluxy.Core.Epg.Outcomes.EpgRefreshSummary summary;

            try
            {
                var service = Fixture.Factory.Services.GetRequiredService<EpgRefreshService>();
                summary = await service.RefreshDueAsync(cancellationToken);
            }
            finally
            {
                await using var connection = await Fixture.OpenConnectionAsync();
                await TestDataSeeder.DropEpgDataFailureTriggerAsync(
                    connection,
                    "epg_sweep_persist_failure_test",
                    cancellationToken);
            }

            Assert.Equal(2, summary.SourcesConsidered);
            Assert.Equal(2, summary.SourcesDue);
            Assert.Equal(1, summary.SourcesRefreshed);
            Assert.Equal(1, summary.SourcesFailed);
            Assert.Equal(1, summary.ProgrammesStored);
            Assert.Equal(0, summary.ProgrammesSkipped);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(0, summary.RowsPruned);

            // The failed source is fetched first, so the healthy source's persistence runs after
            // the failed SaveChanges on the same sweep.
            Assert.Equal(
                new[] { failedUrl, healthyUrl },
                Fixture.Factory.EpgFetcher.Calls.ToArray());

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var afterFailed = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    failedId,
                    cancellationToken);

                Assert.Equal("old-a-raw", before.RawData);
                Assert.Null(afterFailed.RawData);
                Assert.Equal(before.LastEpgUpdatedAt, afterFailed.LastEpgUpdatedAt);
                Assert.Equal(before.CreatedAt, afterFailed.CreatedAt);
                Assert.Equal(before.UpdatedAt, afterFailed.UpdatedAt);
                Assert.Equal(1, await TestDataSeeder.CountEpgDataAsync(connection, failedId, cancellationToken));
                Assert.Equal(1, await TestDataSeeder.CountEpgDataAsync(connection, healthyId, cancellationToken));

                var healthyColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    healthyId,
                    cancellationToken);

                Assert.Null(healthyColumns.RawData);
                Assert.Equal(Now, healthyColumns.LastEpgUpdatedAt);
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var failedRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = failedId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("Old A", Assert.Single(failedRows).Title);

            var healthyRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = healthyId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Equal("B committed", Assert.Single(healthyRows).Title);
        }

        private async Task ReplaceAsync(
            Guid sourceId,
            IReadOnlyList<EpgData> programmes,
            DateTimeOffset refreshedAt,
            CancellationToken cancellationToken)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await unitOfWork.ExecuteInTransactionAsync(
                async token =>
                {
                    await repository.ReplaceForSourceAsync(
                        sourceId,
                        programmes,
                        refreshedAt,
                        token);

                    await unitOfWork.SaveChangesAsync(token);
                    return true;
                },
                cancellationToken);
        }

        private static EpgData Programme(
            Guid sourceId,
            string channelId,
            string title,
            DateTimeOffset end)
            => new()
            {
                Id = Guid.NewGuid(),
                SourceId = sourceId,
                ChannelId = channelId,
                Title = title,
                StartDate = end.AddHours(-1),
                EndDate = end,
                Description = null,
                Language = null
            };
    }
}
