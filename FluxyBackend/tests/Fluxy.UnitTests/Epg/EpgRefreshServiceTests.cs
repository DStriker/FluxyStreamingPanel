using Fluxy.Application;
using Fluxy.Application.Epg.Services;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Options;
using Fluxy.Core.Epg.Outcomes;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Persistence.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The sweep service against hand-written fakes: due filtering, per-source isolation, the
    /// transaction/save boundary, prune timing, the gate, cancellation and log hygiene.
    /// </summary>
    public sealed class EpgRefreshServiceTests
    {
        private static readonly DateTimeOffset Now =
            new(2026, 12, 25, 4, 0, 0, TimeSpan.Zero);

        [Fact]
        public async Task OnlyDueSourcesAreFetchedAndEachPersistsInOneTransactionAndSave()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var due = Source("Due", "https://due.test/guide.xml", lastUpdatedAt: null, daysKeep: 7);
            var notDue = Source(
                "Done",
                "https://done.test/guide.xml",
                lastUpdatedAt: Now.AddMinutes(-30),
                daysKeep: 7);
            var yesterday = Source(
                "Yesterday",
                "https://yesterday.test/guide.xml",
                lastUpdatedAt: new DateTimeOffset(2026, 12, 24, 3, 10, 0, TimeSpan.Zero),
                daysKeep: 2);

            harness.Repository.Sources.AddRange([due, notDue, yesterday]);
            harness.Repository.GuideChannels.AddRange(
                [GuideChannel(due.Id), GuideChannel(yesterday.Id)]);
            harness.Repository.PruneCounts[due.Id] = 2;
            harness.Repository.PruneCounts[yesterday.Id] = 1;

            var dueXml = Xml(
                "<title>One</title>",
                "<title>Two</title>",
                "<title>   </title>");
            var yesterdayXml = Xml("<title>Three</title>");

            harness.Fetcher.Handler = (url, _) => Task.FromResult(
                url == due.Url
                    ? Succeeded(dueXml)
                    : Succeeded(yesterdayXml));

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(3, summary.SourcesConsidered);
            Assert.Equal(2, summary.SourcesDue);
            Assert.Equal(2, summary.SourcesRefreshed);
            Assert.Equal(0, summary.SourcesFailed);
            Assert.Empty(summary.FailedSources);
            Assert.Equal(3, summary.ProgrammesStored);
            Assert.Equal(1, summary.ProgrammesSkipped);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(3, summary.RowsPruned);

            Assert.Equal([due.Url, yesterday.Url], harness.Fetcher.Calls);

            Assert.Equal(2, harness.Repository.Replaces.Count);
            var dueReplace = harness.Repository.Replaces.Single(call => call.SourceId == due.Id);
            Assert.Equal(Now, dueReplace.RefreshedAt);
            Assert.Equal(2, dueReplace.Programmes.Count);
            Assert.True(dueReplace.InTransaction);

            var yesterdayReplace = harness.Repository.Replaces.Single(call => call.SourceId == yesterday.Id);
            Assert.Equal(Now, yesterdayReplace.RefreshedAt);
            Assert.True(yesterdayReplace.InTransaction);

            Assert.Equal(2, harness.UnitOfWork.TransactionCalls);
            Assert.Equal(2, harness.UnitOfWork.SaveCalls);
            Assert.All(harness.UnitOfWork.SaveInsideTransaction, inside => Assert.True(inside));

            Assert.Equal(3, harness.Repository.PruneCalls.Count);
            Assert.Contains(
                harness.Repository.PruneCalls,
                call => call.SourceId == due.Id && call.Cutoff == Now - TimeSpan.FromDays(7));
            Assert.Contains(
                harness.Repository.PruneCalls,
                call => call.SourceId == notDue.Id && call.Cutoff == Now - TimeSpan.FromDays(7));
            Assert.Contains(
                harness.Repository.PruneCalls,
                call => call.SourceId == yesterday.Id && call.Cutoff == Now - TimeSpan.FromDays(2));

            Assert.Equal(3, harness.Repository.PruneUnusedCalls.Count);
            Assert.Contains(due.Id, harness.Repository.PruneUnusedCalls);
            Assert.Contains(notDue.Id, harness.Repository.PruneUnusedCalls);
            Assert.Contains(yesterday.Id, harness.Repository.PruneUnusedCalls);
            Assert.Equal(3, harness.Repository.ClearRawDataCalls.Count);
            Assert.Contains(notDue.Id, harness.Repository.ClearRawDataCalls);
            Assert.Contains(due.Id, harness.Repository.ClearRawDataCalls);
            Assert.Contains(yesterday.Id, harness.Repository.ClearRawDataCalls);
        }

        [Fact]
        public async Task CleanupRunsForEverySourceIncludingFailedAndNotDueAndFoldsUnusedRowsIntoRowsPruned()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var failed = Source("Failed source", "https://failed.test/guide.xml");
            var notDue = Source(
                "Not due source",
                "https://not-due.test/guide.xml",
                lastUpdatedAt: Now);
            harness.Repository.Sources.AddRange([failed, notDue]);
            harness.Repository.PruneCounts[failed.Id] = 1;
            harness.Repository.PruneUnusedCounts[failed.Id] = 2;
            harness.Repository.PruneCounts[notDue.Id] = 3;
            harness.Repository.PruneUnusedCounts[notDue.Id] = 4;

            harness.Fetcher.Handler = (_, _) => Task.FromResult(new EpgSourceFetchOutcome
            {
                Succeeded = false,
                Failure = EpgRefreshFailure.HttpFailure
            });

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(1, summary.SourcesDue);
            Assert.Equal(0, summary.SourcesRefreshed);
            Assert.Equal(1, summary.SourcesFailed);
            Assert.Equal(failed.Id, Assert.Single(summary.FailedSources).SourceId);
            Assert.Equal(10, summary.RowsPruned);
            Assert.Equal([failed.Id, notDue.Id], harness.Repository.PruneCalls.Select(call => call.SourceId).ToArray());
            Assert.Equal([failed.Id, notDue.Id], harness.Repository.PruneUnusedCalls.ToArray());
            Assert.Equal([failed.Id, notDue.Id], harness.Repository.ClearRawDataCalls.ToArray());
        }

        [Fact]
        public async Task CleanupFailuresAreLogOnlyAndDoNotStopOtherSourcesOrEnterFailedSources()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var broken = Source("Broken cleanup", "https://broken-cleanup.test/guide.xml", lastUpdatedAt: Now);
            var healthy = Source("Healthy cleanup", "https://healthy-cleanup.test/guide.xml", lastUpdatedAt: Now);
            harness.Repository.Sources.AddRange([broken, healthy]);
            harness.Repository.PruneUnusedFailures.Add(broken.Id);
            harness.Repository.ClearRawDataFailures.Add(broken.Id);
            harness.Repository.PruneCounts[healthy.Id] = 2;
            harness.Repository.PruneUnusedCounts[healthy.Id] = 3;

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(0, summary.SourcesFailed);
            Assert.Empty(summary.FailedSources);
            Assert.Equal(5, summary.RowsPruned);
            Assert.Equal([broken.Id, healthy.Id], harness.Repository.PruneCalls.Select(call => call.SourceId).ToArray());
            Assert.Equal(2, harness.Repository.PruneUnusedCalls.Count);
            Assert.Equal(2, harness.Repository.ClearRawDataCalls.Count);
            Assert.Contains(healthy.Id, harness.Repository.ClearRawDataCalls);

            var logs = string.Join("\n", harness.Logger.Messages);
            Assert.Contains(broken.Id.ToString(), logs);
            Assert.Contains("InvalidOperationException", logs);
            Assert.DoesNotContain("prune-secret", logs);
            Assert.DoesNotContain("RAW_GUIDE_MARKER", logs);
            Assert.DoesNotContain("https://", logs);
        }

        [Fact]
        public async Task FetchParseAndPersistenceFailuresAreIsolatedAndLoggedByCategory()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var fetchFailure = Source("Fetch failure", "https://fetch.test/guide.xml");
            var throwFailure = Source("Throw failure", "https://throw.test/guide.xml");
            var parseFailure = Source("Parse failure", "https://parse.test/guide.xml");
            var persistFailure = Source("Persist failure", "https://persist.test/guide.xml");
            var success = Source("Success source", "https://success.test/guide.xml");

            harness.Repository.Sources.AddRange(
                [fetchFailure, throwFailure, parseFailure, persistFailure, success]);
            harness.Repository.GuideChannels.Add(GuideChannel(success.Id));
            harness.Repository.FailReplaceSources.Add(persistFailure.Id);

            var validXml = Xml("<title>Kept</title>");

            harness.Fetcher.Handler = (url, _) =>
            {
                if (url == fetchFailure.Url)
                {
                    return Task.FromResult(new EpgSourceFetchOutcome
                    {
                        Succeeded = false,
                        Failure = EpgRefreshFailure.HttpFailure
                    });
                }

                if (url == throwFailure.Url)
                {
                    throw new InvalidOperationException(
                        "secret-url https://throw.test/guide.xml RAW_GUIDE_MARKER");
                }

                if (url == parseFailure.Url)
                {
                    return Task.FromResult(Succeeded(
                        "<tv><programme start=\"1\" stop=\"2\" channel=\"c\"><title>X</title>"));
                }

                return Task.FromResult(Succeeded(validXml));
            };

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(5, summary.SourcesDue);
            Assert.Equal(1, summary.SourcesRefreshed);
            Assert.Equal(4, summary.SourcesFailed);
            Assert.Equal(summary.SourcesFailed, summary.FailedSources.Count);
            Assert.Equal(
                new[]
                {
                    (fetchFailure.Id, fetchFailure.Name, EpgRefreshFailure.HttpFailure),
                    (throwFailure.Id, throwFailure.Name, EpgRefreshFailure.Unexpected),
                    (parseFailure.Id, parseFailure.Name, EpgRefreshFailure.InvalidXml),
                    (persistFailure.Id, persistFailure.Name, EpgRefreshFailure.PersistenceFailed)
                },
                summary.FailedSources
                    .Select(entry => (entry.SourceId, entry.SourceName, entry.Failure))
                    .ToArray());
            Assert.DoesNotContain(summary.FailedSources, entry => entry.SourceId == success.Id);
            Assert.Equal(1, summary.ProgrammesStored);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(5, harness.Repository.PruneCalls.Count);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);

            Assert.Equal(1, harness.UnitOfWork.SaveCalls);
            Assert.Contains(harness.Repository.Replaces, call => call.SourceId == success.Id);
            Assert.DoesNotContain(harness.Repository.Replaces, call => call.SourceId == fetchFailure.Id);

            // The persistence failure source is attempted before the success source, so this
            // sweep exercises failure followed by a later source's successful save.
            Assert.Equal(
                new[] { persistFailure.Id, success.Id },
                harness.Repository.Replaces.Select(call => call.SourceId).ToArray());

            var logs = string.Join("\n", harness.Logger.Messages);
            Assert.Contains(nameof(EpgRefreshFailure.HttpFailure), logs);
            Assert.Contains(nameof(EpgRefreshFailure.Unexpected), logs);
            Assert.Contains(nameof(EpgRefreshFailure.InvalidXml), logs);
            Assert.Contains(nameof(EpgRefreshFailure.PersistenceFailed), logs);
            Assert.Contains(fetchFailure.Id.ToString(), logs);
            Assert.Contains("Success source", logs);

            Assert.DoesNotContain("https://", logs);
            Assert.DoesNotContain("RAW_GUIDE_MARKER", logs);
            Assert.DoesNotContain("secret-url", logs);
            Assert.DoesNotContain("<tv>", logs);
        }

        [Fact]
        public async Task AFetchFailureWithoutACategoryRecordsInvalidXmlInTheFailureList()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var source = Source("Uncategorised fetch failure", "https://uncategorised.test/guide.xml");
            harness.Repository.Sources.Add(source);

            harness.Fetcher.Handler = (_, _) => Task.FromResult(new EpgSourceFetchOutcome
            {
                Succeeded = false,
                Failure = null
            });

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(1, summary.SourcesFailed);
            Assert.Equal(summary.SourcesFailed, summary.FailedSources.Count);
            var failure = Assert.Single(summary.FailedSources);
            Assert.Equal(source.Id, failure.SourceId);
            Assert.Equal(source.Name, failure.SourceName);
            Assert.Equal(EpgRefreshFailure.InvalidXml, failure.Failure);
            Assert.Contains(
                nameof(EpgRefreshFailure.InvalidXml),
                string.Join("\n", harness.Logger.Messages));
        }

        [Fact]
        public async Task APruneFailureOnOneSourceIsLoggedAndTheOtherSourcesStillPrune()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var broken = Source("Broken prune", "https://broken.test/guide.xml", lastUpdatedAt: Now);
            var healthy = Source("Healthy prune", "https://healthy.test/guide.xml", lastUpdatedAt: Now);
            harness.Repository.Sources.AddRange([broken, healthy]);
            harness.Repository.PruneFailures.Add(broken.Id);
            harness.Repository.PruneCounts[healthy.Id] = 4;

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(0, summary.SourcesDue);
            Assert.Equal(0, summary.SourcesRefreshed);
            Assert.Equal(0, summary.SourcesFailed);
            Assert.Empty(summary.FailedSources);
            Assert.Equal(4, summary.RowsPruned);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Empty(harness.Fetcher.Calls);
            Assert.Equal(2, harness.Repository.PruneCalls.Count);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);

            var logs = string.Join("\n", harness.Logger.Messages);
            Assert.Contains(broken.Id.ToString(), logs);
            Assert.Contains("InvalidOperationException", logs);
            Assert.DoesNotContain("prune-secret", logs);
        }

        [Fact]
        public async Task TheGateSerializesConcurrentSweeps()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            harness.Repository.Sources.Add(Source("Gate source", "https://gate.test/guide.xml"));

            var firstEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseFirst = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var calls = 0;

            harness.Fetcher.Handler = async (_, token) =>
            {
                var call = Interlocked.Increment(ref calls);

                if (call == 1)
                {
                    firstEntered.TrySetResult();
                    await releaseFirst.Task.WaitAsync(token);
                }

                return Succeeded(Xml("<title>Gate</title>"));
            };

            var first = harness.Service.RefreshDueAsync(cancellationToken);
            await firstEntered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

            var second = harness.Service.RefreshDueAsync(cancellationToken);

            await Task.Delay(100, cancellationToken);

            Assert.Single(harness.Fetcher.Calls);

            releaseFirst.TrySetResult();

            await Task.WhenAll(first, second);

            Assert.Equal(2, harness.Fetcher.Calls.Count);
            Assert.Equal(2, harness.Repository.Replaces.Count);
            Assert.Equal(1, harness.Fetcher.MaxActive);
        }

        [Fact]
        public async Task CallerCancellationPropagatesAndReleasesTheGate()
        {
            await using var harness = new Harness(Now);
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken);

            harness.Repository.Sources.Add(Source("Cancel source", "https://cancel.test/guide.xml"));

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = true;

            harness.Fetcher.Handler = async (_, token) =>
            {
                if (first)
                {
                    first = false;
                    entered.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }

                return Succeeded(Xml("<title>After cancel</title>"));
            };

            var pending = harness.Service.RefreshDueAsync(cancellation.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

            var summary = await harness.Service.RefreshDueAsync(TestContext.Current.CancellationToken);

            Assert.Equal(1, summary.SourcesRefreshed);
            Assert.Single(harness.Repository.Replaces);
        }

        [Fact]
        public async Task TopLevelListingFailurePropagatesAndReleasesTheGate()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            harness.Repository.ListException = new InvalidOperationException("listing failed");

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.Service.RefreshDueAsync(cancellationToken));

            Assert.Equal("listing failed", failure.Message);

            harness.Repository.ListException = null;
            harness.Repository.Sources.Add(Source("After listing", "https://listing.test/guide.xml"));
            harness.Fetcher.Handler = (_, _) => Task.FromResult(Succeeded(Xml("<title>Recovered</title>")));

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(1, summary.SourcesRefreshed);
        }

        [Fact]
        public async Task AnEmptySourceListIsAZeroSummary()
        {
            await using var harness = new Harness(Now);

            var summary = await harness.Service.RefreshDueAsync(TestContext.Current.CancellationToken);

            Assert.Equal(0, summary.SourcesConsidered);
            Assert.Equal(0, summary.SourcesDue);
            Assert.Equal(0, summary.SourcesFailed);
            Assert.Empty(summary.FailedSources);
            Assert.Equal(0, summary.RowsPruned);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Empty(harness.Fetcher.Calls);
            Assert.Empty(harness.Repository.PruneCalls);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);
        }

        [Fact]
        public async Task UsedChannelsAreFilteredPerSourceByExactPairAndGuideChannelsAreReadOnce()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var sourceA = Source("Source A", "https://a.test/guide.xml");
            var sourceB = Source("Source B", "https://b.test/guide.xml");
            var sourceC = Source("Source C", "https://c.test/guide.xml");
            harness.Repository.Sources.AddRange([sourceA, sourceB, sourceC]);
            harness.Repository.GuideChannels.AddRange(
                [
                    GuideChannel(sourceA.Id, "only-a"),
                    GuideChannel(sourceA.Id, "only-a"),
                    GuideChannel(sourceB.Id, "shared")
                ]);

            var xmlA =
                "<tv>" +
                ProgrammeXml("only-a", "<title>A used</title>") +
                ProgrammeXml("shared", "<title>A unused</title>") +
                "</tv>";
            var xmlB =
                "<tv>" +
                ProgrammeXml("shared", "<title>B used</title>") +
                ProgrammeXml("only-a", "<title>B unused</title>") +
                "</tv>";
            var xmlC = XmlFor("shared", "<title>C unused</title>");

            harness.Fetcher.Handler = (url, _) => Task.FromResult(
                Succeeded(url == sourceA.Url ? xmlA : url == sourceB.Url ? xmlB : xmlC));

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(3, summary.SourcesRefreshed);
            Assert.Equal(2, summary.ProgrammesStored);
            Assert.Equal(0, summary.ProgrammesSkipped);
            Assert.Equal(3, summary.ProgrammesIgnored);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);

            var replaceA = harness.Repository.Replaces.Single(call => call.SourceId == sourceA.Id);
            var replaceB = harness.Repository.Replaces.Single(call => call.SourceId == sourceB.Id);
            var replaceC = harness.Repository.Replaces.Single(call => call.SourceId == sourceC.Id);

            Assert.Equal("A used", Assert.Single(replaceA.Programmes).Title);
            Assert.Equal("only-a", Assert.Single(replaceA.Programmes).ChannelId);
            Assert.Equal("B used", Assert.Single(replaceB.Programmes).Title);
            Assert.Equal("shared", Assert.Single(replaceB.Programmes).ChannelId);
            Assert.Empty(replaceC.Programmes);
        }

        [Fact]
        public async Task StoredSkippedAndIgnoredAreCountedAndLoggedSeparatelyWithoutRawGuide()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var source = Source("Mixed source", "https://mixed.test/guide.xml");
            harness.Repository.Sources.Add(source);
            harness.Repository.GuideChannels.Add(GuideChannel(source.Id, "used"));

            var xml =
                "<tv>" +
                ProgrammeXml("used", "<title>Kept</title>") +
                ProgrammeXml("used", "<title>   </title>") +
                "<programme start=\"bad\" stop=\"bad\" channel=\"unused\">" +
                "<title>RAW_GUIDE_MARKER</title></programme>" +
                "<programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"   \">" +
                "<title>Blank</title></programme>" +
                ProgrammeXml("unused", "<title>Ignored</title>") +
                "</tv>";

            harness.Fetcher.Handler = (_, _) => Task.FromResult(Succeeded(xml));

            var summary = await harness.Service.RefreshDueAsync(cancellationToken);

            Assert.Equal(1, summary.SourcesRefreshed);
            Assert.Equal(1, summary.ProgrammesStored);
            Assert.Equal(2, summary.ProgrammesSkipped);
            Assert.Equal(2, summary.ProgrammesIgnored);

            var replaced = harness.Repository.Replaces.Single();
            Assert.Equal("Kept", Assert.Single(replaced.Programmes).Title);

            var logs = harness.Logger.Messages;
            Assert.Equal(
                2,
                logs.Count(message => message.Contains(
                    "1 programme(s) stored, 2 skipped, 2 ignored",
                    StringComparison.Ordinal)));
            Assert.DoesNotContain("https://", string.Join("\n", logs));
            Assert.DoesNotContain("RAW_GUIDE_MARKER", string.Join("\n", logs));
            Assert.DoesNotContain("<tv>", string.Join("\n", logs));
        }

        [Fact]
        public async Task GuideChannelListingFailurePropagatesBeforeFetchOrPruneAndReleasesTheGate()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var source = Source("Guide channel listing", "https://channels.test/guide.xml");
            harness.Repository.Sources.Add(source);
            harness.Repository.GuideChannelsException =
                new InvalidOperationException("guide channels failed");

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.Service.RefreshAllAsync(cancellationToken));

            Assert.Equal("guide channels failed", failure.Message);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);
            Assert.Empty(harness.Fetcher.Calls);
            Assert.Empty(harness.Repository.Replaces);
            Assert.Empty(harness.Repository.PruneCalls);

            harness.Repository.GuideChannelsException = null;
            harness.Repository.GuideChannels.Add(GuideChannel(source.Id));
            harness.Fetcher.Handler = (_, _) =>
                Task.FromResult(Succeeded(Xml("<title>Recovered</title>")));

            var outcome = await harness.Service.RefreshAllAsync(cancellationToken);

            Assert.Equal(EpgRefreshAction.Completed, outcome.Action);
            Assert.Equal(1, outcome.Summary!.SourcesRefreshed);
            Assert.Equal(1, outcome.Summary.ProgrammesStored);
            Assert.Equal(2, harness.Repository.GuideChannelsCalls);
            Assert.Single(harness.Repository.Replaces);
        }

        [Fact]
        public async Task ForcedSweepRefreshesEverySourceWithTheSchedulerDisabledAndNoScheduleMode()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            harness.Options.Enabled = false;
            harness.Options.RefreshTime = null;
            harness.Options.RefreshInterval = null;

            var fresh = Source(
                "Fresh source",
                "https://fresh.test/guide.xml",
                lastUpdatedAt: Now.AddMinutes(-30),
                daysKeep: 7);
            var older = Source(
                "Older source",
                "https://older.test/guide.xml",
                lastUpdatedAt: Now.AddDays(-3),
                daysKeep: 2);

            harness.Repository.Sources.AddRange([fresh, older]);
            harness.Repository.GuideChannels.AddRange([GuideChannel(fresh.Id), GuideChannel(older.Id)]);
            harness.Repository.PruneCounts[fresh.Id] = 1;
            harness.Repository.PruneCounts[older.Id] = 2;

            var freshXml = Xml("<title>Fresh one</title>", "<title>Fresh two</title>");
            var olderXml = Xml("<title>Older one</title>", "<title>   </title>");

            harness.Fetcher.Handler = (url, _) => Task.FromResult(
                url == fresh.Url ? Succeeded(freshXml) : Succeeded(olderXml));

            var outcome = await harness.Service.RefreshAllAsync(cancellationToken);

            Assert.Equal(EpgRefreshAction.Completed, outcome.Action);
            var summary = Assert.IsType<EpgRefreshSummary>(outcome.Summary);

            Assert.Equal(2, summary.SourcesConsidered);
            Assert.Equal(2, summary.SourcesDue);
            Assert.Equal(2, summary.SourcesRefreshed);
            Assert.Equal(0, summary.SourcesFailed);
            Assert.Empty(summary.FailedSources);
            Assert.Equal(3, summary.ProgrammesStored);
            Assert.Equal(1, summary.ProgrammesSkipped);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(3, summary.RowsPruned);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);

            Assert.Equal([fresh.Url, older.Url], harness.Fetcher.Calls);

            Assert.Equal(2, harness.Repository.Replaces.Count);
            Assert.All(harness.Repository.Replaces, call => Assert.Equal(Now, call.RefreshedAt));
            Assert.All(harness.Repository.Replaces, call => Assert.True(call.InTransaction));
            Assert.Equal(2, harness.UnitOfWork.SaveCalls);

            Assert.Equal(2, harness.Repository.PruneCalls.Count);
            Assert.Contains(
                harness.Repository.PruneCalls,
                call => call.SourceId == fresh.Id && call.Cutoff == Now - TimeSpan.FromDays(7));
            Assert.Contains(
                harness.Repository.PruneCalls,
                call => call.SourceId == older.Id && call.Cutoff == Now - TimeSpan.FromDays(2));

            Assert.Contains(
                "The EPG refresh sweep finished",
                string.Join("\n", harness.Logger.Messages));
        }

        [Fact]
        public async Task ForcedSweepNeverResolvesTheScheduleSettings()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            harness.Options.Enabled = false;
            harness.Options.TimeZone = "Not/AZone";
            harness.Options.RefreshTime = "not-a-time";

            var source = Source(
                "Schedule-free",
                "https://schedule-free.test/guide.xml",
                lastUpdatedAt: Now);
            harness.Repository.Sources.Add(source);

            harness.Fetcher.Handler = (_, _) => Task.FromResult(Succeeded(Xml("<title>Forced</title>")));

            var outcome = await harness.Service.RefreshAllAsync(cancellationToken);

            Assert.Equal(EpgRefreshAction.Completed, outcome.Action);
            Assert.Equal(1, outcome.Summary!.SourcesConsidered);
            Assert.Equal(1, outcome.Summary.SourcesDue);
            Assert.Equal(1, outcome.Summary.SourcesRefreshed);
            Assert.Single(harness.Repository.Replaces);
        }

        [Fact]
        public async Task ForcedSweepCountsFailedSourcesAndStillCompletesAndPrunesEverySource()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            var failing = Source("Failing source", "https://failing.test/guide.xml");
            var healthy = Source("Healthy source", "https://healthy.test/guide.xml");
            harness.Repository.Sources.AddRange([failing, healthy]);
            harness.Repository.GuideChannels.Add(GuideChannel(healthy.Id));
            harness.Repository.PruneCounts[healthy.Id] = 2;

            var healthyXml = Xml("<title>Kept</title>");

            harness.Fetcher.Handler = (url, _) => Task.FromResult(
                url == failing.Url
                    ? new EpgSourceFetchOutcome
                    {
                        Succeeded = false,
                        Failure = EpgRefreshFailure.HttpFailure
                    }
                    : Succeeded(healthyXml));

            var outcome = await harness.Service.RefreshAllAsync(cancellationToken);

            Assert.Equal(EpgRefreshAction.Completed, outcome.Action);
            var summary = outcome.Summary!;

            Assert.Equal(2, summary.SourcesConsidered);
            Assert.Equal(2, summary.SourcesDue);
            Assert.Equal(1, summary.SourcesRefreshed);
            Assert.Equal(1, summary.SourcesFailed);
            Assert.Equal(summary.SourcesFailed, summary.FailedSources.Count);
            var failure = Assert.Single(summary.FailedSources);
            Assert.Equal(failing.Id, failure.SourceId);
            Assert.Equal(failing.Name, failure.SourceName);
            Assert.Equal(EpgRefreshFailure.HttpFailure, failure.Failure);
            Assert.Equal(1, summary.ProgrammesStored);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(2, summary.RowsPruned);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);

            Assert.DoesNotContain(harness.Repository.Replaces, call => call.SourceId == failing.Id);
            Assert.Contains(harness.Repository.Replaces, call => call.SourceId == healthy.Id);
            Assert.Equal(2, harness.Repository.PruneCalls.Count);
        }

        [Fact]
        public async Task ForcedSweepWithNoSourcesCompletesWithZerosAndNeverFetches()
        {
            await using var harness = new Harness(Now);

            var outcome = await harness.Service.RefreshAllAsync(TestContext.Current.CancellationToken);

            Assert.Equal(EpgRefreshAction.Completed, outcome.Action);
            var summary = Assert.IsType<EpgRefreshSummary>(outcome.Summary);

            Assert.Equal(0, summary.SourcesConsidered);
            Assert.Equal(0, summary.SourcesDue);
            Assert.Equal(0, summary.SourcesRefreshed);
            Assert.Equal(0, summary.SourcesFailed);
            Assert.Empty(summary.FailedSources);
            Assert.Equal(0, summary.ProgrammesStored);
            Assert.Equal(0, summary.ProgrammesSkipped);
            Assert.Equal(0, summary.ProgrammesIgnored);
            Assert.Equal(0, summary.RowsPruned);
            Assert.Empty(harness.Fetcher.Calls);
            Assert.Empty(harness.Repository.Replaces);
            Assert.Empty(harness.Repository.PruneCalls);
            Assert.Equal(1, harness.Repository.GuideChannelsCalls);
        }

        [Fact]
        public async Task ForcedSweepAnswersInProgressImmediatelyWhileAScheduledSweepHoldsTheGate()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            harness.Repository.Sources.Add(Source("Gate source", "https://gate.test/guide.xml"));

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            harness.Fetcher.Handler = async (_, token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
                return Succeeded(Xml("<title>Gate</title>"));
            };

            var scheduled = harness.Service.RefreshDueAsync(cancellationToken);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

            var busy = await harness.Service
                .RefreshAllAsync(cancellationToken)
                .WaitAsync(TimeSpan.FromSeconds(2), cancellationToken);

            Assert.Equal(EpgRefreshAction.InProgress, busy.Action);
            Assert.Null(busy.Summary);
            Assert.Single(harness.Fetcher.Calls);
            Assert.Empty(harness.Repository.Replaces);
            Assert.Empty(harness.Repository.PruneCalls);

            release.TrySetResult();
            var scheduledSummary = await scheduled;
            Assert.Equal(1, scheduledSummary.SourcesRefreshed);

            var next = await harness.Service.RefreshAllAsync(cancellationToken);

            Assert.Equal(EpgRefreshAction.Completed, next.Action);
            Assert.Equal(1, next.Summary!.SourcesRefreshed);
            Assert.Equal(2, harness.Fetcher.Calls.Count);
            Assert.Equal(2, harness.Repository.Replaces.Count);
        }

        [Fact]
        public async Task ScheduledSweepWaitsForAHeldManualSweepAndRunsAfterRelease()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            harness.Repository.Sources.Add(Source("Shared gate", "https://shared.test/guide.xml"));

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            harness.Fetcher.Handler = async (_, token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
                return Succeeded(Xml("<title>Shared</title>"));
            };

            var manual = harness.Service.RefreshAllAsync(cancellationToken);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

            var scheduled = harness.Service.RefreshDueAsync(cancellationToken);
            await Task.Delay(100, cancellationToken);

            Assert.Single(harness.Fetcher.Calls);

            release.TrySetResult();

            var manualOutcome = await manual;
            var scheduledSummary = await scheduled;

            Assert.Equal(EpgRefreshAction.Completed, manualOutcome.Action);
            Assert.Equal(1, scheduledSummary.SourcesRefreshed);
            Assert.Equal(2, harness.Fetcher.Calls.Count);
            Assert.Equal(1, harness.Fetcher.MaxActive);
        }

        [Fact]
        public async Task ForcedSweepReleasesTheGateAfterAListingFailureAndAfterCancellation()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness(Now);

            harness.Repository.ListException = new InvalidOperationException("listing failed");

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                harness.Service.RefreshAllAsync(cancellationToken));

            Assert.Equal("listing failed", failure.Message);

            harness.Repository.ListException = null;
            harness.Repository.Sources.Add(Source("Recovered", "https://recovered.test/guide.xml"));

            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var first = true;

            harness.Fetcher.Handler = async (_, token) =>
            {
                if (first)
                {
                    first = false;
                    entered.TrySetResult();
                    await Task.Delay(Timeout.InfiniteTimeSpan, token);
                }

                return Succeeded(Xml("<title>Recovered</title>"));
            };

            var pending = harness.Service.RefreshAllAsync(cancellation.Token);
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
            cancellation.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

            var outcome = await harness.Service.RefreshAllAsync(cancellationToken);

            Assert.Equal(EpgRefreshAction.Completed, outcome.Action);
            Assert.Equal(1, outcome.Summary!.SourcesRefreshed);
            Assert.Single(harness.Repository.Replaces);
        }

        [Fact]
        public void TheCoreInterfaceForwardsToTheSameSingletonInstance()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddOptions();
            services.AddApplicationServices();

            using var provider = services.BuildServiceProvider();
            var concrete = provider.GetRequiredService<EpgRefreshService>();
            var contract = provider.GetRequiredService<IEpgRefreshService>();

            Assert.Same(concrete, contract);
        }

        private static EpgRefreshSourceRow Source(
            string name,
            string url,
            DateTimeOffset? lastUpdatedAt = null,
            int daysKeep = 7)
            => new()
            {
                Id = Guid.NewGuid(),
                Name = name,
                Url = url,
                DaysKeep = daysKeep,
                LastEpgUpdatedAt = lastUpdatedAt
            };

        private static EpgSourceFetchOutcome Succeeded(string xml)
            => new() { Succeeded = true, Xml = xml };

        private static EpgGuideChannelRow GuideChannel(Guid sourceId, string channelKey = "ch")
            => new()
            {
                SourceId = sourceId,
                ChannelKey = channelKey,
                StreamName = "Stream",
                LogoUrl = null,
                SourceLastEpgUpdatedAt = null
            };

        private static string ProgrammeXml(string channel, string inner)
            => "<programme start=\"20260101000000\" stop=\"20260101010000\" " +
                $"channel=\"{channel}\">{inner}</programme>";

        private static string Xml(params string[] programmeInners)
            => XmlFor("ch", programmeInners);

        private static string XmlFor(string channel, params string[] programmeInners)
            => "<tv>" + string.Concat(programmeInners.Select(inner =>
                ProgrammeXml(channel, inner))) + "</tv>";

        private sealed record ReplaceCall(
            Guid SourceId,
            IReadOnlyList<EpgData> Programmes,
            DateTimeOffset RefreshedAt,
            bool InTransaction);

        private sealed record PruneCall(Guid SourceId, DateTimeOffset Cutoff);

        private sealed class FakeEpgDataRepository : IEpgDataRepository
        {
            private readonly object _gate = new();

            public List<EpgRefreshSourceRow> Sources { get; } = [];

            public List<EpgGuideChannelRow> GuideChannels { get; } = [];

            public Exception? ListException { get; set; }

            public Exception? GuideChannelsException { get; set; }

            public int GuideChannelsCalls { get; private set; }

            public List<ReplaceCall> Replaces { get; } = [];

            public HashSet<Guid> FailReplaceSources { get; } = [];

            public List<PruneCall> PruneCalls { get; } = [];

            public HashSet<Guid> PruneFailures { get; } = [];

            public Dictionary<Guid, int> PruneCounts { get; } = [];

            public List<Guid> PruneUnusedCalls { get; } = [];

            public HashSet<Guid> PruneUnusedFailures { get; } = [];

            public Dictionary<Guid, int> PruneUnusedCounts { get; } = [];

            public List<Guid> ClearRawDataCalls { get; } = [];

            public HashSet<Guid> ClearRawDataFailures { get; } = [];

            public FakeUnitOfWork? UnitOfWork { get; set; }

            public Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                if (ListException is { } exception)
                {
                    throw exception;
                }

                return Task.FromResult<IReadOnlyList<EpgRefreshSourceRow>>(Sources.ToList());
            }

            public Task ReplaceForSourceAsync(
                Guid sourceId,
                IReadOnlyList<EpgData> programmes,
                DateTimeOffset refreshedAt,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    Replaces.Add(new ReplaceCall(
                        sourceId,
                        programmes.ToList(),
                        refreshedAt,
                        UnitOfWork?.InTransaction ?? false));
                }

                if (FailReplaceSources.Contains(sourceId))
                {
                    throw new InvalidOperationException("forced persistence failure RAW_GUIDE_MARKER");
                }

                return Task.CompletedTask;
            }

            public Task<int> PruneAsync(
                Guid sourceId,
                DateTimeOffset cutoff,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    PruneCalls.Add(new PruneCall(sourceId, cutoff));
                }

                if (PruneFailures.Contains(sourceId))
                {
                    throw new InvalidOperationException("forced prune failure prune-secret RAW_GUIDE_MARKER");
                }

                return Task.FromResult(PruneCounts.GetValueOrDefault(sourceId));
            }

            public Task<int> PruneUnusedAsync(
                Guid sourceId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    PruneUnusedCalls.Add(sourceId);
                }

                if (PruneUnusedFailures.Contains(sourceId))
                {
                    throw new InvalidOperationException("forced cleanup failure prune-secret RAW_GUIDE_MARKER");
                }

                return Task.FromResult(PruneUnusedCounts.GetValueOrDefault(sourceId));
            }

            public Task<int> ClearRawDataAsync(
                Guid sourceId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    ClearRawDataCalls.Add(sourceId);
                }

                if (ClearRawDataFailures.Contains(sourceId))
                {
                    throw new InvalidOperationException("forced raw clear failure prune-secret RAW_GUIDE_MARKER");
                }

                return Task.FromResult(1);
            }

            public Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    GuideChannelsCalls++;
                }

                if (GuideChannelsException is { } exception)
                {
                    throw exception;
                }

                return Task.FromResult<IReadOnlyList<EpgGuideChannelRow>>(
                    GuideChannels.ToList());
            }

            public Task<IReadOnlyList<EpgData>> ListProgrammesAsync(
                IReadOnlyCollection<EpgGuideMapping> mappings,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<EpgPlaylistAccessRow?> GetPlaylistAccessAsync(
                string playlistId,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<EpgData?> FindProgrammeAtAsync(
                Guid sourceId,
                string channelKey,
                DateTimeOffset instant,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();
        }

        private sealed class FakeUnitOfWork : IUnitOfWork
        {
            private readonly object _gate = new();

            public bool InTransaction { get; private set; }

            public int TransactionCalls { get; private set; }

            public int SaveCalls { get; private set; }

            public List<bool> SaveInsideTransaction { get; } = [];

            public async Task<T> ExecuteInTransactionAsync<T>(
                Func<CancellationToken, Task<T>> work,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    TransactionCalls++;
                }

                InTransaction = true;

                try
                {
                    return await work(cancellationToken);
                }
                finally
                {
                    InTransaction = false;
                }
            }

            public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    SaveCalls++;
                    SaveInsideTransaction.Add(InTransaction);
                }

                return Task.CompletedTask;
            }
        }

        private sealed class FakeFetcher : IEpgSourceFetcher
        {
            private readonly object _gate = new();
            private readonly List<string> _calls = [];
            private int _active;
            private int _maxActive;

            public Func<string, CancellationToken, Task<EpgSourceFetchOutcome>> Handler { get; set; } =
                (_, _) => Task.FromResult(new EpgSourceFetchOutcome
                {
                    Succeeded = false,
                    Failure = EpgRefreshFailure.Unexpected
                });

            public IReadOnlyList<string> Calls
            {
                get
                {
                    lock (_gate)
                    {
                        return _calls.ToList();
                    }
                }
            }

            public int MaxActive => _maxActive;

            public async Task<EpgSourceFetchOutcome> FetchAsync(
                string sourceUrl,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    _calls.Add(sourceUrl);
                    _active++;
                    _maxActive = Math.Max(_maxActive, _active);
                }

                try
                {
                    return await Handler(sourceUrl, cancellationToken);
                }
                finally
                {
                    lock (_gate)
                    {
                        _active--;
                    }
                }
            }
        }

        private sealed class RecordingLogger<T> : ILogger<T>
        {
            private readonly object _gate = new();
            private readonly List<string> _messages = [];

            public IReadOnlyList<string> Messages
            {
                get
                {
                    lock (_gate)
                    {
                        return _messages.ToList();
                    }
                }
            }

            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull
                => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                var line = formatter(state, exception);

                if (exception is not null)
                {
                    line += " | " + exception;
                }

                lock (_gate)
                {
                    _messages.Add(line);
                }
            }
        }

        private sealed class Harness : IAsyncDisposable
        {
            private readonly ServiceProvider _provider;

            public Harness(DateTimeOffset now)
            {
                Clock = new FakeTimeProvider(now);
                Repository = new FakeEpgDataRepository();
                UnitOfWork = new FakeUnitOfWork();
                Repository.UnitOfWork = UnitOfWork;
                Fetcher = new FakeFetcher();
                Logger = new RecordingLogger<EpgRefreshService>();
                Options = new EpgOptions
                {
                    Enabled = true,
                    RefreshTime = "03:00",
                    TimeZone = "UTC",
                    RequestTimeoutSeconds = 60,
                    MaxDownloadBytes = 1_000_000,
                    MaxDecompressedBytes = 1_000_000,
                    MaxProgrammesPerSource = 1000,
                    GuideCacheTtlSeconds = 3600
                };

                var services = new ServiceCollection();
                services.AddScoped<IEpgDataRepository>(_ => Repository);
                services.AddScoped<IUnitOfWork>(_ => UnitOfWork);
                _provider = services.BuildServiceProvider();

                Service = new EpgRefreshService(
                    _provider.GetRequiredService<IServiceScopeFactory>(),
                    Fetcher,
                    Clock,
                    Microsoft.Extensions.Options.Options.Create(Options),
                    Logger);
            }

            public FakeTimeProvider Clock { get; }

            public FakeEpgDataRepository Repository { get; }

            public FakeUnitOfWork UnitOfWork { get; }

            public FakeFetcher Fetcher { get; }

            public RecordingLogger<EpgRefreshService> Logger { get; }

            public EpgOptions Options { get; }

            public EpgRefreshService Service { get; }

            public async ValueTask DisposeAsync()
            {
                await _provider.DisposeAsync();
            }
        }
    }
}
