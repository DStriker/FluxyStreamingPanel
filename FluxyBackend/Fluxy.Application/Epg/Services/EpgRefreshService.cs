using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Options;
using Fluxy.Core.Epg.Outcomes;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Persistence.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Fluxy.Application.Epg.Services
{
    /// <summary>
    /// Runs one refresh sweep: refreshes the due sources (or every source for a forced reload)
    /// keeping only programmes for configured service channels, then prunes stale and unused
    /// rows and clears legacy raw guide data for every source, isolating each source's failure
    /// so the rest of the sweep still runs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Singleton with one permit.</b> The permit serializes concurrent sweeps across both
    /// entry points: the scheduler's due-only <see cref="RefreshDueAsync"/> waits for it, and
    /// the manual forced <see cref="RefreshAllAsync"/> answers in-progress immediately when it is
    /// already held. Two snapshot replacements on one source must never interleave. The permit
    /// is per process, so multi-instance duplicate work is accepted and documented rather than
    /// hidden.
    /// </para>
    /// <para>
    /// <b>It holds no <c>DbContext</c>.</b> A scope is opened for the sweep's list and cleanup,
    /// and each due source's persistence opens its own scope: the replace and save get a fresh
    /// <c>DbContext</c> and transaction, so a failed save's rolled-back rows cannot stay tracked
    /// and be retried by a later source's save in the same sweep. The service owns one
    /// transaction per refreshed source - <c>ReplaceForSourceAsync</c> and
    /// <c>SaveChangesAsync</c> inside <c>ExecuteInTransactionAsync</c> - and immediate cleanup
    /// operations per source afterwards.
    /// </para>
    /// <para>
    /// <b>Logs never carry the URL, the raw guide or the credentials.</b> A per-source line names
    /// the source id and name, the packed failure category and (on success) the duration and
    /// stored/skipped/ignored counts. Corrupt or hostile guide content is data, not something to
    /// copy into a log. The summary's failure list carries only the source id, name and category
    /// for fetch, parse and persistence failures; cleanup failures stay log-only.
    /// </para>
    /// </remarks>
    public sealed class EpgRefreshService : IEpgRefreshService
    {
        private readonly IServiceScopeFactory _scopeFactory;
        private readonly IEpgSourceFetcher _fetcher;
        private readonly TimeProvider _time;
        private readonly IOptions<EpgOptions> _options;
        private readonly ILogger<EpgRefreshService> _logger;
        private readonly SemaphoreSlim _gate = new(1, 1);

        /// <summary>
        /// Initializes a new instance of the <see cref="EpgRefreshService"/> class.
        /// </summary>
        /// <param name="scopeFactory">Factory that opens the sweep's scope.</param>
        /// <param name="fetcher">Fetcher of one source address.</param>
        /// <param name="time">Clock the sweep instant and durations are read from.</param>
        /// <param name="options">Caps, schedule and time zone.</param>
        /// <param name="logger">Logger per-source outcomes and the sweep summary are reported to.</param>
        public EpgRefreshService(
            IServiceScopeFactory scopeFactory,
            IEpgSourceFetcher fetcher,
            TimeProvider time,
            IOptions<EpgOptions> options,
            ILogger<EpgRefreshService> logger)
        {
            _scopeFactory = scopeFactory;
            _fetcher = fetcher;
            _time = time;
            _options = options;
            _logger = logger;
        }

        /// <summary>
        /// Runs one complete refresh sweep for the due sources and answers its summary.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the sweep.</param>
        public async Task<EpgRefreshSummary> RefreshDueAsync(
            CancellationToken cancellationToken = default)
        {
            await _gate.WaitAsync(cancellationToken);

            try
            {
                return await SweepAsync(force: false, cancellationToken);
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <inheritdoc />
        public async Task<EpgRefreshOutcome> RefreshAllAsync(
            CancellationToken cancellationToken = default)
        {
            if (!await _gate.WaitAsync(0, cancellationToken))
            {
                return new EpgRefreshOutcome
                {
                    Action = EpgRefreshAction.InProgress,
                    Summary = null
                };
            }

            try
            {
                var summary = await SweepAsync(force: true, cancellationToken);

                return new EpgRefreshOutcome
                {
                    Action = EpgRefreshAction.Completed,
                    Summary = summary
                };
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Runs one sweep and answers its summary. The caller owns the gate.
        /// </summary>
        /// <param name="force">
        /// True for a manual reload: every source is refreshed regardless of due state, and the
        /// schedule settings are neither resolved nor consulted; false for the due-only sweep.
        /// </param>
        /// <param name="cancellationToken">Token to cancel the sweep.</param>
        private async Task<EpgRefreshSummary> SweepAsync(
            bool force,
            CancellationToken cancellationToken)
        {
            var options = _options.Value;
            var now = _time.GetUtcNow();
            TimeZoneInfo? timeZone = null;
            TimeOnly? refreshTime = null;

            if (!force)
            {
                timeZone = ResolveTimeZone(options);
                refreshTime = ResolveRefreshTime(options);
            }

            await using var scope = _scopeFactory.CreateAsyncScope();
            var repository = scope.ServiceProvider.GetRequiredService<IEpgDataRepository>();

            // A listing failure is not a sweep result: it propagates to the caller - the
            // scheduler's tick guard logs it, and the reload endpoint answers the existing 500
            // envelope - and lets a later sweep try again.
            var sources = await repository.ListRefreshTargetsAsync(cancellationToken);
            var guideChannels = await repository.ListGuideChannelsAsync(cancellationToken);

            // The configured pairs come from the public guide's own channel rule (non-null
            // source id and non-blank key, every stream status): a source without any configured
            // channel gets an empty set, never null, so it stores nothing.
            var allowedBySource = new Dictionary<Guid, HashSet<string>>();

            foreach (var group in guideChannels.GroupBy(row => row.SourceId))
            {
                var channels = new HashSet<string>(StringComparer.Ordinal);
                channels.UnionWith(group.Select(row => row.ChannelKey));
                allowedBySource[group.Key] = channels;
            }

            var emptyAllowed = new HashSet<string>(StringComparer.Ordinal);

            var considered = sources.Count;
            var due = 0;
            var refreshed = 0;
            var stored = 0;
            var skipped = 0;
            var ignored = 0;
            var pruned = 0;
            var failedSources = new List<EpgRefreshSourceFailure>();

            foreach (var source in sources)
            {
                if (!force
                    && !EpgSchedulePolicy.IsDue(
                        now,
                        source.LastEpgUpdatedAt,
                        timeZone!,
                        refreshTime,
                        options.RefreshInterval))
                {
                    continue;
                }

                due++;
                var started = _time.GetTimestamp();

                var fetchOutcome = await FetchAsync(source, cancellationToken);

                if (fetchOutcome is null)
                {
                    failedSources.Add(new EpgRefreshSourceFailure
                    {
                        SourceId = source.Id,
                        SourceName = source.Name,
                        Failure = EpgRefreshFailure.Unexpected
                    });

                    continue;
                }

                if (!fetchOutcome.Succeeded || fetchOutcome.Xml is null)
                {
                    var failure = fetchOutcome.Failure ?? EpgRefreshFailure.InvalidXml;

                    failedSources.Add(new EpgRefreshSourceFailure
                    {
                        SourceId = source.Id,
                        SourceName = source.Name,
                        Failure = failure
                    });

                    _logger.LogWarning(
                        "The guide source {SourceId} ({SourceName}) could not be fetched ({Failure}).",
                        source.Id,
                        source.Name,
                        failure);

                    continue;
                }

                var xmlText = fetchOutcome.Xml;
                var allowedChannels = allowedBySource.TryGetValue(source.Id, out var configured)
                    ? configured
                    : emptyAllowed;
                var parsed = EpgXmlTvParser.Parse(
                    xmlText,
                    source.Id,
                    options.MaxProgrammesPerSource,
                    options.MaxDecompressedBytes,
                    allowedChannels);

                if (!parsed.Succeeded)
                {
                    var failure = parsed.Failure ?? EpgRefreshFailure.InvalidXml;

                    failedSources.Add(new EpgRefreshSourceFailure
                    {
                        SourceId = source.Id,
                        SourceName = source.Name,
                        Failure = failure
                    });

                    _logger.LogWarning(
                        "The guide source {SourceId} ({SourceName}) could not be parsed ({Failure}).",
                        source.Id,
                        source.Name,
                        failure);

                    continue;
                }

                if (!await PersistAsync(
                        source,
                        parsed,
                        now,
                        cancellationToken))
                {
                    failedSources.Add(new EpgRefreshSourceFailure
                    {
                        SourceId = source.Id,
                        SourceName = source.Name,
                        Failure = EpgRefreshFailure.PersistenceFailed
                    });

                    continue;
                }

                refreshed++;
                stored += parsed.Programmes.Count;
                skipped += parsed.SkippedCount;
                ignored += parsed.IgnoredCount;

                _logger.LogInformation(
                    "Refreshed the guide source {SourceId} ({SourceName}) in {DurationMs}ms: " +
                    "{Stored} programme(s) stored, {Skipped} skipped, {Ignored} ignored.",
                    source.Id,
                    source.Name,
                    (long)_time.GetElapsedTime(started).TotalMilliseconds,
                    parsed.Programmes.Count,
                    parsed.SkippedCount,
                    parsed.IgnoredCount);
            }

            foreach (var source in sources)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                }

                try
                {
                    var cutoff = now - TimeSpan.FromDays(source.DaysKeep);
                    pruned += await repository.PruneAsync(source.Id, cutoff, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // A stale-prune failure on one source must not stop the remaining sources or
                    // cleanup; the rows stay until the next sweep.
                    _logger.LogError(
                        "The stale guide rows for source {SourceId} ({SourceName}) could not be " +
                        "pruned ({ExceptionType}).",
                        source.Id,
                        source.Name,
                        exception.GetType().Name);
                }

                try
                {
                    pruned += await repository.PruneUnusedAsync(source.Id, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // Unused-channel cleanup is log-only too; the rows stay until the next sweep.
                    _logger.LogError(
                        "The unused-channel guide rows for source {SourceId} ({SourceName}) " +
                        "could not be cleaned ({ExceptionType}).",
                        source.Id,
                        source.Name,
                        exception.GetType().Name);
                }

                try
                {
                    await repository.ClearRawDataAsync(source.Id, cancellationToken);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    // Clearing a legacy raw guide is log-only; the unused blob stays until the
                    // next sweep while configured-channel rows and timestamps remain untouched.
                    _logger.LogError(
                        "The legacy raw guide for source {SourceId} ({SourceName}) could not be " +
                        "cleared ({ExceptionType}).",
                        source.Id,
                        source.Name,
                        exception.GetType().Name);
                }
            }

            var summary = new EpgRefreshSummary
            {
                SourcesConsidered = considered,
                SourcesDue = due,
                SourcesRefreshed = refreshed,
                SourcesFailed = failedSources.Count,
                ProgrammesStored = stored,
                ProgrammesSkipped = skipped,
                ProgrammesIgnored = ignored,
                RowsPruned = pruned,
                FailedSources = failedSources
            };

            _logger.LogInformation(
                "The EPG refresh sweep finished: {SourcesConsidered} source(s) considered, " +
                "{SourcesDue} due, {SourcesRefreshed} refreshed, {SourcesFailed} failed, " +
                "{ProgrammesStored} programme(s) stored, {ProgrammesSkipped} skipped, " +
                "{ProgrammesIgnored} ignored, {RowsPruned} stale or unused row(s) pruned.",
                summary.SourcesConsidered,
                summary.SourcesDue,
                summary.SourcesRefreshed,
                summary.SourcesFailed,
                summary.ProgrammesStored,
                summary.ProgrammesSkipped,
                summary.ProgrammesIgnored,
                summary.RowsPruned);

            return summary;
        }

        /// <summary>
        /// Fetches one source, turning an unexpected exception into a null answer that the loop
        /// counts as a failure while letting caller cancellation through.
        /// </summary>
        private async Task<EpgSourceFetchOutcome?> FetchAsync(
            EpgRefreshSourceRow source,
            CancellationToken cancellationToken)
        {
            try
            {
                return await _fetcher.FetchAsync(source.Url, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "The guide source {SourceId} ({SourceName}) failed unexpectedly while being " +
                    "fetched ({Failure}: {ExceptionType}).",
                    source.Id,
                    source.Name,
                    EpgRefreshFailure.Unexpected,
                    exception.GetType().Name);

                return null;
            }
        }

        /// <summary>
        /// Persists one parsed snapshot in its own scope and transaction and answers whether it
        /// committed.
        /// </summary>
        /// <remarks>
        /// A fresh scope per source gives the replace and save a fresh change tracker. When a
        /// save fails for a reason other than a unique violation, the change tracker keeps the
        /// staged entities even after the transaction rolls back; disposing this scope at the end
        /// of the attempt discards them, so a later source's save cannot re-send the failed
        /// source's rows or source update.
        /// </remarks>
        private async Task<bool> PersistAsync(
            EpgRefreshSourceRow source,
            EpgXmlTvParseResult parsed,
            DateTimeOffset now,
            CancellationToken cancellationToken)
        {
            try
            {
                await using var sourceScope = _scopeFactory.CreateAsyncScope();
                var repository = sourceScope.ServiceProvider.GetRequiredService<IEpgDataRepository>();
                var unitOfWork = sourceScope.ServiceProvider.GetRequiredService<IUnitOfWork>();

                await unitOfWork.ExecuteInTransactionAsync(
                    async transactionToken =>
                    {
                        await repository.ReplaceForSourceAsync(
                            source.Id,
                            parsed.Programmes,
                            now,
                            transactionToken);

                        await unitOfWork.SaveChangesAsync(transactionToken);

                        return true;
                    },
                    cancellationToken);

                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogError(
                    "The guide source {SourceId} ({SourceName}) could not be persisted ({Failure}: " +
                    "{ExceptionType}); the previous snapshot was kept.",
                    source.Id,
                    source.Name,
                    EpgRefreshFailure.PersistenceFailed,
                    exception.GetType().Name);

                return false;
            }
        }

        private static TimeZoneInfo ResolveTimeZone(EpgOptions options)
        {
            if (!EpgOptionsRules.TryResolveTimeZone(options.TimeZone, out var zone))
            {
                throw new InvalidOperationException(
                    $"Epg:{nameof(EpgOptions.TimeZone)} is not a resolvable time zone.");
            }

            return zone;
        }

        private static TimeOnly? ResolveRefreshTime(EpgOptions options)
        {
            if (string.IsNullOrWhiteSpace(options.RefreshTime))
            {
                return null;
            }

            if (!EpgOptionsRules.TryParseRefreshTime(options.RefreshTime, out var time))
            {
                throw new InvalidOperationException(
                    $"Epg:{nameof(EpgOptions.RefreshTime)} is not a valid HH:mm time.");
            }

            return time;
        }
    }
}
