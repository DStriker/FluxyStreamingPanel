using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Users.Enums;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.Epg
{
    /// <summary>
    /// <see cref="IEpgDataRepository"/> against the real database: the transactional snapshot
    /// replace with its raw-data clear and rollback, the immediate stale and unused-channel
    /// prunes, the legacy raw-data clear, the cascade, the guide reads and the playlist access
    /// facts.
    /// </summary>
    public sealed class EpgDataRepositoryTests : IntegrationTestBase
    {
        public EpgDataRepositoryTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task ReplacementSwapsTheSourcesRowsClearsLegacyRawUpdatesTimestampAndAudit()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceA = await CreateSourceAsync("Source A");
            var sourceB = await CreateSourceAsync("Source B");

            var firstRefresh = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
            var secondRefresh = firstRefresh.AddHours(1);

            await ReplaceAsync(
                sourceA,
                [
                    Programme(sourceA, "channel-a", "Old one", firstRefresh, firstRefresh.AddHours(1)),
                    Programme(sourceA, "channel-a", "Old two", firstRefresh.AddHours(1), firstRefresh.AddHours(2))
                ],
                firstRefresh,
                cancellationToken);

            await ReplaceAsync(
                sourceB,
                [Programme(sourceB, "channel-b", "Other source programme", firstRefresh, firstRefresh.AddHours(1))],
                firstRefresh,
                cancellationToken);

            var staleStamp = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddDays(-2));

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.AgeEpgSourceAsync(connection, sourceA, staleStamp, cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceA, "second-raw", cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceB, "other-raw", cancellationToken);
            }

            await ReplaceAsync(
                sourceA,
                [Programme(sourceA, "channel-new", "New one", secondRefresh, secondRefresh.AddHours(1))],
                secondRefresh,
                cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);

                Assert.Null(columns.RawData);
                Assert.Equal(secondRefresh, columns.LastEpgUpdatedAt);
                Assert.Equal(staleStamp, columns.CreatedAt);
                Assert.True(columns.UpdatedAt > staleStamp, "The source's updated_at must move on refresh.");

                var otherColumns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceB,
                    cancellationToken);

                Assert.Equal("other-raw", otherColumns.RawData);
                Assert.Equal(firstRefresh, otherColumns.LastEpgUpdatedAt);
            }

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var rows = await repository.ListProgrammesAsync(
                [
                    new EpgGuideMapping { SourceId = sourceA, ChannelId = "channel-a" },
                    new EpgGuideMapping { SourceId = sourceA, ChannelId = "channel-new" }
                ],
                cancellationToken);

            var row = Assert.Single(rows);
            Assert.Equal("New one", row.Title);
            Assert.Equal("channel-new", row.ChannelId);
            Assert.Equal(sourceA, row.SourceId);

            // Absent rows were removed, and the other source's rows were not touched.
            var otherRows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceB, ChannelId = "channel-b" }],
                cancellationToken);
            Assert.Equal("Other source programme", Assert.Single(otherRows).Title);
        }

        [Fact]
        public async Task AnEmptyProgrammeListClearsRowsAndClearsLegacyRawAndUpdatesTimestamp()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceId = await CreateSourceAsync("Empty snapshot");
            var firstRefresh = new DateTimeOffset(2026, 12, 2, 8, 0, 0, TimeSpan.Zero);
            var secondRefresh = firstRefresh.AddMinutes(30);

            await ReplaceAsync(
                sourceId,
                [Programme(sourceId, "channel", "Old", firstRefresh, firstRefresh.AddHours(1))],
                firstRefresh,
                cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceId, "empty-raw", cancellationToken);
            }

            await ReplaceAsync(sourceId, [], secondRefresh, cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceId,
                    cancellationToken);

                Assert.Null(columns.RawData);
                Assert.Equal(secondRefresh, columns.LastEpgUpdatedAt);
                Assert.Equal(0, await TestDataSeeder.CountEpgDataAsync(connection, sourceId, cancellationToken));
            }

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var rows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceId, ChannelId = "channel" }],
                cancellationToken);
            Assert.Empty(rows);
        }

        [Fact]
        public async Task ARollbackRestoresOldRowsRawAndTimestampWhenAnInsertFailsMidTransaction()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceId = await CreateSourceAsync("Rollback source");
            var firstRefresh = new DateTimeOffset(2026, 12, 3, 9, 0, 0, TimeSpan.Zero);
            var secondRefresh = firstRefresh.AddHours(2);

            await ReplaceAsync(
                sourceId,
                [Programme(sourceId, "channel", "Kept", firstRefresh, firstRefresh.AddHours(1))],
                firstRefresh,
                cancellationToken);

            var staleStamp = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddDays(-1));

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.AgeEpgSourceAsync(connection, sourceId, staleStamp, cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceId, "kept-raw", cancellationToken);
                await TestDataSeeder.InstallEpgDataFailureTriggerAsync(
                    connection,
                    "epg_data_failure_test",
                    "BOOM",
                    cancellationToken);
            }

            Exception? failure = null;

            try
            {
                await ReplaceAsync(
                    sourceId,
                    [
                        Programme(sourceId, "channel", "Replacement", secondRefresh, secondRefresh.AddHours(1)),
                        Programme(sourceId, "channel", "BOOM", secondRefresh.AddHours(1), secondRefresh.AddHours(2))
                    ],
                    secondRefresh,
                    cancellationToken);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                await using var connection = await Fixture.OpenConnectionAsync();
                await TestDataSeeder.DropEpgDataFailureTriggerAsync(
                    connection,
                    "epg_data_failure_test",
                    cancellationToken);
            }

            Assert.NotNull(failure);
            Assert.Contains("forced epg data failure", failure.ToString());

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceId,
                    cancellationToken);

                Assert.Equal("kept-raw", columns.RawData);
                Assert.Equal(firstRefresh, columns.LastEpgUpdatedAt);
                Assert.Equal(staleStamp, columns.CreatedAt);
                Assert.Equal(staleStamp, columns.UpdatedAt);
                Assert.Equal(1, await TestDataSeeder.CountEpgDataAsync(connection, sourceId, cancellationToken));
            }

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var rows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceId, ChannelId = "channel" }],
                cancellationToken);

            Assert.Equal("Kept", Assert.Single(rows).Title);
        }

        [Fact]
        public async Task ReplacingAMissingSourceFailsAndLeavesOtherSourcesAlone()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceId = await CreateSourceAsync("Existing source");
            var firstRefresh = new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(
                sourceId,
                [Programme(sourceId, "channel", "Existing", firstRefresh, firstRefresh.AddHours(1))],
                firstRefresh,
                cancellationToken);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceId, "existing-raw", cancellationToken);
            }

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var missing = Guid.NewGuid();

                var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    ReplaceAsync(
                        repository,
                        unitOfWork,
                        missing,
                        [Programme(missing, "channel", "Nobody", firstRefresh, firstRefresh.AddHours(1))],
                        firstRefresh,
                        cancellationToken));

                Assert.Contains(missing.ToString(), exception.Message);
            }

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var columns = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceId,
                    cancellationToken);

                Assert.Equal("existing-raw", columns.RawData);
                Assert.Equal(firstRefresh, columns.LastEpgUpdatedAt);
            }
        }

        [Fact]
        public async Task PruneDeletesOnlyRowsStrictlyBeforeTheCutoffAndLeavesTheSourceAlone()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceA = await CreateSourceAsync("Prune A");
            var sourceB = await CreateSourceAsync("Prune B");
            var refreshAt = new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);
            var cutoff = new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(
                sourceA,
                [
                    Programme(sourceA, "channel", "Stale", cutoff.AddHours(-1), cutoff.AddSeconds(-1)),
                    Programme(sourceA, "channel", "Boundary", cutoff.AddHours(-1), cutoff),
                    Programme(sourceA, "channel", "Future", cutoff.AddHours(-1), cutoff.AddSeconds(1))
                ],
                refreshAt,
                cancellationToken);

            await ReplaceAsync(
                sourceB,
                [Programme(sourceB, "channel", "Other stale", cutoff.AddDays(-2), cutoff.AddDays(-1))],
                refreshAt,
                cancellationToken);

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            (string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt) before;

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceA, "prune-a-raw", cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceB, "prune-b-raw", cancellationToken);
                before = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);
            }

            var removed = await repository.PruneAsync(sourceA, cutoff, cancellationToken);

            Assert.Equal(1, removed);

            var rowsA = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceA, ChannelId = "channel" }],
                cancellationToken);

            Assert.Equal(
                ["Boundary", "Future"],
                rowsA.Select(row => row.Title).OrderBy(title => title, StringComparer.Ordinal).ToList());

            var rowsB = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceB, ChannelId = "channel" }],
                cancellationToken);

            Assert.Equal("Other stale", Assert.Single(rowsB).Title);

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var after = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);

                Assert.Equal(before.RawData, after.RawData);
                Assert.Equal(before.LastEpgUpdatedAt, after.LastEpgUpdatedAt);
                Assert.Equal(before.CreatedAt, after.CreatedAt);
                Assert.Equal(before.UpdatedAt, after.UpdatedAt);
            }

            Assert.Equal("prune-a-raw", before.RawData);
        }

        [Fact]
        public async Task PruneUnusedDeletesOnlyRowsWhoseExactSourceChannelPairIsNotConfigured()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceA = await CreateSourceAsync("Unused A");
            var sourceB = await CreateSourceAsync("Unused B");
            var sourceC = await CreateSourceAsync("Unused C");
            var refreshAt = new DateTimeOffset(2026, 12, 9, 12, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(
                sourceA,
                [
                    Programme(sourceA, "shared", "A shared", refreshAt, refreshAt.AddHours(1)),
                    Programme(sourceA, "only-a", "A only-a", refreshAt, refreshAt.AddHours(1)),
                    Programme(sourceA, "unmapped", "A unmapped", refreshAt, refreshAt.AddHours(1))
                ],
                refreshAt,
                cancellationToken);

            await ReplaceAsync(
                sourceB,
                [
                    Programme(sourceB, "shared", "B shared", refreshAt, refreshAt.AddHours(1)),
                    Programme(sourceB, "only-b", "B only-b", refreshAt, refreshAt.AddHours(1))
                ],
                refreshAt,
                cancellationToken);

            await ReplaceAsync(
                sourceC,
                [
                    Programme(sourceC, "one", "C one", refreshAt, refreshAt.AddHours(1)),
                    Programme(sourceC, "two", "C two", refreshAt, refreshAt.AddHours(1))
                ],
                refreshAt,
                cancellationToken);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "A shared running",
                    sourceA,
                    "shared",
                    VideoStreamStatus.Running,
                    cancellationToken: cancellationToken);

                // A duplicate stream for the same pair must not change membership.
                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "A shared duplicate",
                    sourceA,
                    "shared",
                    VideoStreamStatus.Stopped,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "A only-a stopped",
                    sourceA,
                    "only-a",
                    VideoStreamStatus.Stopped,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "B only-b running",
                    sourceB,
                    "only-b",
                    VideoStreamStatus.Running,
                    cancellationToken: cancellationToken);
            }

            var staleStamp = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddDays(-2));
            (string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt) beforeA;
            (string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt) beforeB;

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.AgeEpgSourceAsync(connection, sourceA, staleStamp, cancellationToken);
                await TestDataSeeder.AgeEpgSourceAsync(connection, sourceB, staleStamp, cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceA, "unused-a-raw", cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceB, "unused-b-raw", cancellationToken);
                beforeA = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);
                beforeB = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceB,
                    cancellationToken);
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var removedA = await repository.PruneUnusedAsync(sourceA, cancellationToken);

            Assert.Equal(1, removedA);
            Assert.Equal(
                ["A only-a", "A shared"],
                (await repository.ListProgrammesAsync(
                    [
                        new EpgGuideMapping { SourceId = sourceA, ChannelId = "shared" },
                        new EpgGuideMapping { SourceId = sourceA, ChannelId = "only-a" }
                    ],
                    cancellationToken))
                    .Select(row => row.Title)
                    .OrderBy(title => title, StringComparer.Ordinal)
                    .ToList());
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceA, ChannelId = "unmapped" }],
                cancellationToken));

            // Source A's cleanup leaves source B's same-key row alone; source B's own cleanup
            // deletes that pair because B never configured it, while B's configured pair stays.
            var bSharedAfterA = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceB, ChannelId = "shared" }],
                cancellationToken);
            Assert.Equal("B shared", Assert.Single(bSharedAfterA).Title);

            var removedB = await repository.PruneUnusedAsync(sourceB, cancellationToken);

            Assert.Equal(1, removedB);
            Assert.Empty(await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceB, ChannelId = "shared" }],
                cancellationToken));
            Assert.Equal(
                "B only-b",
                Assert.Single(await repository.ListProgrammesAsync(
                    [new EpgGuideMapping { SourceId = sourceB, ChannelId = "only-b" }],
                    cancellationToken)).Title);

            Assert.Equal(
                2,
                (await repository.ListProgrammesAsync(
                    [
                        new EpgGuideMapping { SourceId = sourceA, ChannelId = "shared" },
                        new EpgGuideMapping { SourceId = sourceA, ChannelId = "only-a" }
                    ],
                    cancellationToken)).Count);

            var removedC = await repository.PruneUnusedAsync(sourceC, cancellationToken);

            Assert.Equal(2, removedC);
            Assert.Empty(await repository.ListProgrammesAsync(
                [
                    new EpgGuideMapping { SourceId = sourceC, ChannelId = "one" },
                    new EpgGuideMapping { SourceId = sourceC, ChannelId = "two" }
                ],
                cancellationToken));

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var afterA = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);
                var afterB = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceB,
                    cancellationToken);

                Assert.Equal("unused-a-raw", beforeA.RawData);
                Assert.Equal("unused-b-raw", beforeB.RawData);
                Assert.Equal(beforeA, afterA);
                Assert.Equal(beforeB, afterB);
            }
        }

        [Fact]
        public async Task ClearRawDataClearsOnlyTheTargetAndLeavesTimestampsAndOtherSourcesAlone()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceA = await CreateSourceAsync("Clear raw A");
            var sourceB = await CreateSourceAsync("Clear raw B");
            var refreshAt = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(sourceA, [], refreshAt, cancellationToken);
            await ReplaceAsync(sourceB, [], refreshAt, cancellationToken);

            var staleStamp = TruncateToMicroseconds(DateTimeOffset.UtcNow.AddDays(-2));
            (string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt) beforeA;
            (string? RawData, DateTimeOffset? LastEpgUpdatedAt, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt) beforeB;

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                await TestDataSeeder.AgeEpgSourceAsync(connection, sourceA, staleStamp, cancellationToken);
                await TestDataSeeder.AgeEpgSourceAsync(connection, sourceB, staleStamp, cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceA, "raw-a", cancellationToken);
                await TestDataSeeder.SetEpgSourceRawDataAsync(connection, sourceB, "raw-b", cancellationToken);
                beforeA = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);
                beforeB = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceB,
                    cancellationToken);
            }

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            Assert.Equal(1, await repository.ClearRawDataAsync(sourceA, cancellationToken));
            Assert.Equal(0, await repository.ClearRawDataAsync(sourceA, cancellationToken));
            Assert.Equal(0, await repository.ClearRawDataAsync(Guid.NewGuid(), cancellationToken));

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                var afterA = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceA,
                    cancellationToken);
                var afterB = await TestDataSeeder.ReadEpgSourceRefreshColumnsAsync(
                    connection,
                    sourceB,
                    cancellationToken);

                Assert.Equal("raw-a", beforeA.RawData);
                Assert.Null(afterA.RawData);
                Assert.Equal(beforeA.LastEpgUpdatedAt, afterA.LastEpgUpdatedAt);
                Assert.Equal(beforeA.CreatedAt, afterA.CreatedAt);
                Assert.Equal(beforeA.UpdatedAt, afterA.UpdatedAt);
                Assert.Equal(beforeB, afterB);
            }
        }

        [Fact]
        public async Task DeletingASourceCascadesItsProgrammeRows()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceId = await CreateSourceAsync("Cascade source");
            var refreshAt = new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(
                sourceId,
                [
                    Programme(sourceId, "one", "One", refreshAt, refreshAt.AddHours(1)),
                    Programme(sourceId, "two", "Two", refreshAt, refreshAt.AddHours(1))
                ],
                refreshAt,
                cancellationToken);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var sources = scope.ServiceProvider.GetRequiredService<IEpgSourceRepository>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                Assert.True(await sources.RemoveAsync(sourceId, cancellationToken));
                await unitOfWork.SaveChangesAsync(cancellationToken);
            }

            await using (var connection = await Fixture.OpenConnectionAsync())
            {
                Assert.Equal(0, await TestDataSeeder.CountEpgDataAsync(connection, sourceId, cancellationToken));
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var rows = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceId, ChannelId = "one" }],
                cancellationToken);

            Assert.Empty(rows);
        }

        [Fact]
        public async Task GuideChannelsListConfiguredVideoStreamsAcrossStatusesAndExcludeTheRest()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceId = await CreateSourceAsync("Channels source");
            var refreshAt = new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(sourceId, [], refreshAt, cancellationToken);

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "Alpha",
                    sourceId,
                    "ch-one",
                    VideoStreamStatus.Running,
                    "https://logos.test/a.png",
                    cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "Beta",
                    sourceId,
                    "ch-two",
                    VideoStreamStatus.Stopped,
                    logoUrl: null,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "Blank key",
                    sourceId,
                    "   ",
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "Tab and newline key",
                    sourceId,
                    "\t\n",
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "Non-breaking space key",
                    sourceId,
                    "\u00A0",
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateVideoStreamWithEpgAsync(
                    services,
                    "No source",
                    epgSourceId: null,
                    epgChannelKey: "lonely",
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateAudioStreamAsync(
                    services,
                    "Audio only",
                    cancellationToken);

                await TestDataSeeder.CreateVideoStreamAsync(
                    services,
                    "Unconfigured",
                    cancellationToken);
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
            var rows = await repository.ListGuideChannelsAsync(cancellationToken);

            Assert.Equal(2, rows.Count);

            var alpha = rows.Single(row => row.StreamName == "Alpha");
            Assert.Equal(sourceId, alpha.SourceId);
            Assert.Equal("ch-one", alpha.ChannelKey);
            Assert.Equal("https://logos.test/a.png", alpha.LogoUrl);
            Assert.Equal(refreshAt, alpha.SourceLastEpgUpdatedAt);

            var beta = rows.Single(row => row.StreamName == "Beta");
            Assert.Equal(sourceId, beta.SourceId);
            Assert.Equal("ch-two", beta.ChannelKey);
            Assert.Null(beta.LogoUrl);
            Assert.Equal(refreshAt, beta.SourceLastEpgUpdatedAt);
        }

        [Fact]
        public async Task ListProgrammesMatchesExactSourceAndChannelPairsOnly()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            var sourceA = await CreateSourceAsync("Pairs A");
            var sourceB = await CreateSourceAsync("Pairs B");
            var refreshAt = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

            await ReplaceAsync(
                sourceA,
                [
                    Programme(sourceA, "shared", "A shared", refreshAt, refreshAt.AddHours(1)),
                    Programme(sourceA, "only-a", "A only", refreshAt, refreshAt.AddHours(2))
                ],
                refreshAt,
                cancellationToken);

            await ReplaceAsync(
                sourceB,
                [
                    Programme(sourceB, "shared", "B shared", refreshAt, refreshAt.AddHours(1)),
                    Programme(sourceB, "only-b", "B only", refreshAt, refreshAt.AddHours(2))
                ],
                refreshAt,
                cancellationToken);

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var shared = await repository.ListProgrammesAsync(
                [new EpgGuideMapping { SourceId = sourceA, ChannelId = "shared" }],
                cancellationToken);

            Assert.Equal("A shared", Assert.Single(shared).Title);

            var mixed = await repository.ListProgrammesAsync(
                [
                    new EpgGuideMapping { SourceId = sourceA, ChannelId = "shared" },
                    new EpgGuideMapping { SourceId = sourceB, ChannelId = "only-b" }
                ],
                cancellationToken);

            Assert.Equal(
                ["A shared", "B only"],
                mixed.Select(row => row.Title).OrderBy(title => title, StringComparer.Ordinal).ToList());

            var none = await repository.ListProgrammesAsync([], cancellationToken);

            Assert.Empty(none);
        }

        [Fact]
        public async Task PlaylistAccessAnswersStoredFactsAndNothingForUnknownOrWrongCaseIds()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            const string playlistId = "0123456789abcdef0123456789abcdef";
            var expireAt = new DateTimeOffset(2027, 1, 2, 3, 4, 5, TimeSpan.Zero);
            Guid ownerId;
            Guid subscriptionId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                ownerId = await TestDataSeeder.CreateUserAsync(
                    scope.ServiceProvider,
                    "accessowner",
                    "Password1",
                    UserRole.Client,
                    cancellationToken: cancellationToken);

                subscriptionId = await TestDataSeeder.CreateSubscriptionAsync(
                    scope.ServiceProvider,
                    ownerId,
                    ownerId,
                    cancellationToken,
                    expireAt: expireAt,
                    isTrial: true,
                    playlistId: playlistId);
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var row = await repository.GetPlaylistAccessAsync(playlistId, cancellationToken);

            Assert.NotNull(row);
            Assert.Equal(expireAt, row!.ExpireAt);
            Assert.False(row.OwnerBlocked);
            Assert.True(row.EffectiveTrial);

            Assert.Null(await repository.GetPlaylistAccessAsync(
                playlistId.ToUpperInvariant(),
                cancellationToken));
            Assert.Null(await repository.GetPlaylistAccessAsync(
                "ffffffffffffffffffffffffffffffff",
                cancellationToken));

            Assert.True(subscriptionId != Guid.Empty && ownerId != Guid.Empty);
        }

        [Fact]
        public async Task PlaylistAccessMarksABlockedOwnerOrBlockedGroupAndHonoursAnAttachedPlan()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            Guid blockedOwnerId;
            Guid blockedGroupUserId;
            Guid plainPlanId;
            Guid trialPlanId;

            await using (var scope = Fixture.Factory.Services.CreateAsyncScope())
            {
                var services = scope.ServiceProvider;

                blockedOwnerId = await TestDataSeeder.CreateUserAsync(
                    services,
                    "blockedowner",
                    "Password1",
                    UserRole.Client,
                    status: UserStatus.Blocked,
                    cancellationToken: cancellationToken);

                var blockedGroupId = await TestDataSeeder.CreateGroupAsync(
                    services,
                    "Blocked clients",
                    UserRole.Client,
                    UserStatus.Blocked,
                    cancellationToken);

                blockedGroupUserId = await TestDataSeeder.CreateUserAsync(
                    services,
                    "blockedmember",
                    "Password1",
                    UserRole.Client,
                    groupId: blockedGroupId,
                    cancellationToken: cancellationToken);

                plainPlanId = await TestDataSeeder.CreateTariffPlanAsync(
                    services,
                    "Plain plan",
                    isTrial: false,
                    cancellationToken: cancellationToken);

                trialPlanId = await TestDataSeeder.CreateTariffPlanAsync(
                    services,
                    "Trial plan",
                    isTrial: true,
                    cancellationToken: cancellationToken);

                await TestDataSeeder.CreateSubscriptionAsync(
                    services,
                    blockedOwnerId,
                    blockedOwnerId,
                    cancellationToken,
                    playlistId: "11111111111111111111111111111111");

                await TestDataSeeder.CreateSubscriptionAsync(
                    services,
                    blockedGroupUserId,
                    blockedGroupUserId,
                    cancellationToken,
                    playlistId: "22222222222222222222222222222222");

                // Stored trial false, attached plan is a trial: the plan wins.
                await TestDataSeeder.CreateSubscriptionAsync(
                    services,
                    blockedGroupUserId,
                    blockedGroupUserId,
                    cancellationToken,
                    isTrial: false,
                    tariffPlanId: trialPlanId,
                    playlistId: "33333333333333333333333333333333");

                // Stored trial true, attached plan is not a trial: the plan wins.
                await TestDataSeeder.CreateSubscriptionAsync(
                    services,
                    blockedGroupUserId,
                    blockedGroupUserId,
                    cancellationToken,
                    isTrial: true,
                    tariffPlanId: plainPlanId,
                    playlistId: "44444444444444444444444444444444");
            }

            await using var readScope = Fixture.Factory.Services.CreateAsyncScope();
            var repository = readScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            var blocked = await repository.GetPlaylistAccessAsync(
                "11111111111111111111111111111111",
                cancellationToken);
            Assert.NotNull(blocked);
            Assert.True(blocked!.OwnerBlocked);

            var groupBlocked = await repository.GetPlaylistAccessAsync(
                "22222222222222222222222222222222",
                cancellationToken);
            Assert.NotNull(groupBlocked);
            Assert.True(groupBlocked!.OwnerBlocked);
            Assert.False(groupBlocked.EffectiveTrial);

            var planTrial = await repository.GetPlaylistAccessAsync(
                "33333333333333333333333333333333",
                cancellationToken);
            Assert.NotNull(planTrial);
            Assert.True(planTrial!.EffectiveTrial);

            var planNotTrial = await repository.GetPlaylistAccessAsync(
                "44444444444444444444444444444444",
                cancellationToken);
            Assert.NotNull(planNotTrial);
            Assert.False(planNotTrial!.EffectiveTrial);
        }

        private async Task<Guid> CreateSourceAsync(string name)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            return await TestDataSeeder.CreateEpgSourceAsync(
                scope.ServiceProvider,
                name,
                cancellationToken: TestContext.Current.CancellationToken);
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

            await ReplaceAsync(
                repository,
                unitOfWork,
                sourceId,
                programmes,
                refreshedAt,
                cancellationToken);
        }

        private static async Task ReplaceAsync(
            IEpgDataRepository repository,
            IUnitOfWork unitOfWork,
            Guid sourceId,
            IReadOnlyList<EpgData> programmes,
            DateTimeOffset refreshedAt,
            CancellationToken cancellationToken = default)
        {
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

        /// <summary>
        /// Truncates an instant to the microsecond precision PostgreSQL's timestamptz stores,
        /// so a value written through SQL compares equal to the one read back.
        /// </summary>
        private static DateTimeOffset TruncateToMicroseconds(DateTimeOffset value)
        {
            var ticks = value.UtcTicks - (value.UtcTicks % TimeSpan.TicksPerMicrosecond);

            return new DateTimeOffset(ticks, TimeSpan.Zero);
        }

        private static EpgData Programme(
            Guid sourceId,
            string channelId,
            string title,
            DateTimeOffset start,
            DateTimeOffset end,
            string? language = null,
            string? description = null)
            => new()
            {
                Id = Guid.NewGuid(),
                SourceId = sourceId,
                ChannelId = channelId,
                Title = title,
                Language = language,
                StartDate = start,
                EndDate = end,
                Description = description
            };
    }
}
