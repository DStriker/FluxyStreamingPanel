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
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The hosted scheduler driven by a manual clock: the Testing no-op, the enabled switch,
    /// tick-interval honor, sequential ticks, error isolation and cancellation.
    /// </summary>
    public sealed class EpgSchedulerTests
    {
        private static readonly DateTimeOffset Start =
            new(2026, 12, 25, 3, 30, 0, TimeSpan.Zero);

        [Fact]
        public async Task TheTestingEnvironmentNeverRunsASweep()
        {
            await using var harness = new Harness("Testing", Start, enabled: true);

            await harness.StartAsync();
            await harness.RunTicksAsync(ticks: 3);

            Assert.Equal(0, harness.Repository.ListCalls);
            Assert.Empty(harness.Fetcher.Calls);
            Assert.Empty(harness.Repository.ReplaceCalls);
            Assert.Empty(harness.Repository.PruneCalls);
        }

        [Fact]
        public async Task ADisabledSwitchSkipsEveryTickWithoutResolvingTheDatabase()
        {
            await using var harness = new Harness("Development", Start, enabled: false);

            await harness.StartAsync();
            await harness.RunTicksAsync(ticks: 3);

            Assert.Equal(0, harness.Repository.ListCalls);
            Assert.Empty(harness.Fetcher.Calls);
        }

        [Fact]
        public async Task ATickRunsOnlyAfterTheConfiguredIntervalAndThenFetches()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness("Development", Start, enabled: true, tickSeconds: 60);

            await harness.StartAsync();

            Assert.True(await harness.Clock.WaitForPendingTimerAsync());

            harness.Clock.Advance(TimeSpan.FromSeconds(59));
            await Task.Delay(30, cancellationToken);

            Assert.Empty(harness.Fetcher.Calls);

            harness.Clock.Advance(TimeSpan.FromSeconds(1));
            await harness.WaitUntilAsync(() => harness.Fetcher.Calls.Count == 1, cancellationToken);
            Assert.True(await harness.Clock.WaitForPendingTimerAsync());

            Assert.Single(harness.Fetcher.Calls);
            Assert.Single(harness.Repository.ReplaceCalls);
            Assert.Single(harness.Repository.PruneCalls);
        }

        [Fact]
        public async Task ASlowRefreshPreventsAnOverlappingSecondTick()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness("Development", Start, enabled: true);

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            harness.Fetcher.Handler = async (_, token) =>
            {
                entered.TrySetResult();
                await release.Task.WaitAsync(token);
                return Succeeded();
            };

            await harness.StartAsync();

            Assert.True(await harness.Clock.WaitForPendingTimerAsync());
            harness.Clock.Advance(TimeSpan.FromSeconds(60));

            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

            // The tick is still blocked in the fetcher; advancing time again cannot start a
            // second tick because the loop awaits the first.
            harness.Clock.Advance(TimeSpan.FromSeconds(60));
            await Task.Delay(50, cancellationToken);

            Assert.Single(harness.Fetcher.Calls);
            Assert.Equal(1, harness.Fetcher.MaxActive);

            release.TrySetResult();

            Assert.True(await harness.Clock.WaitForPendingTimerAsync());
            harness.Clock.Advance(TimeSpan.FromSeconds(60));

            await harness.WaitUntilAsync(() => harness.Fetcher.Calls.Count == 2, cancellationToken);

            Assert.Equal(2, harness.Fetcher.Calls.Count);
            Assert.Equal(1, harness.Fetcher.MaxActive);
        }

        [Fact]
        public async Task ATickExceptionIsLoggedAndTheNextTickStillRuns()
        {
            var cancellationToken = TestContext.Current.CancellationToken;
            await using var harness = new Harness("Development", Start, enabled: true);

            harness.Repository.ListFailuresRemaining = 1;

            await harness.StartAsync();
            await harness.RunTicksAsync(ticks: 1);

            var logs = string.Join("\n", harness.Logger.Messages);
            Assert.Contains("EPG scheduler tick failed", logs);
            Assert.Contains("listing failed", logs);

            await harness.RunTicksAsync(ticks: 1);

            await harness.WaitUntilAsync(() => harness.Fetcher.Calls.Count == 1, cancellationToken);
            Assert.Single(harness.Repository.ReplaceCalls);
        }

        [Fact]
        public async Task CancellationWhileWaitingExitsCleanly()
        {
            await using var harness = new Harness("Development", Start, enabled: true);

            await harness.StartAsync();
            Assert.True(await harness.Clock.WaitForPendingTimerAsync());

            await harness.Scheduler.StopAsync(CancellationToken.None);

            Assert.True(harness.Scheduler.ExecuteTask is { IsCompletedSuccessfully: true });
        }

        [Fact]
        public async Task CancellationDuringATickExitsCleanly()
        {
            await using var harness = new Harness("Development", Start, enabled: true);

            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            harness.Fetcher.Handler = async (_, token) =>
            {
                entered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return Succeeded();
            };

            await harness.StartAsync();
            Assert.True(await harness.Clock.WaitForPendingTimerAsync());
            harness.Clock.Advance(TimeSpan.FromSeconds(60));

            await entered.Task.WaitAsync(
                TimeSpan.FromSeconds(5),
                TestContext.Current.CancellationToken);

            await harness.Scheduler.StopAsync(CancellationToken.None);

            Assert.True(harness.Scheduler.ExecuteTask is { IsCompletedSuccessfully: true });
        }

        private static EpgSourceFetchOutcome Succeeded()
            => new()
            {
                Succeeded = true,
                Xml = "<tv><programme start=\"20260101000000\" stop=\"20260101010000\" " +
                    "channel=\"ch\"><title>Show</title></programme></tv>"
            };

        private sealed record ReplaceCall(Guid SourceId);

        private sealed class FakeRepository : IEpgDataRepository
        {
            private readonly object _gate = new();

            public List<EpgRefreshSourceRow> Sources { get; } = [];

            public List<EpgGuideChannelRow> GuideChannels { get; } = [];

            public int ListFailuresRemaining { get; set; }

            public int ListCalls { get; private set; }

            public List<ReplaceCall> ReplaceCalls { get; } = [];

            public List<Guid> PruneCalls { get; } = [];

            public Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();

                lock (_gate)
                {
                    ListCalls++;

                    if (ListFailuresRemaining > 0)
                    {
                        ListFailuresRemaining--;
                        throw new InvalidOperationException("listing failed");
                    }

                    return Task.FromResult<IReadOnlyList<EpgRefreshSourceRow>>(Sources.ToList());
                }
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
                    ReplaceCalls.Add(new ReplaceCall(sourceId));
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
                    PruneCalls.Add(sourceId);
                }

                return Task.FromResult(0);
            }

            public Task<int> PruneUnusedAsync(
                Guid sourceId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(0);
            }

            public Task<int> ClearRawDataAsync(
                Guid sourceId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult(0);
            }

            public Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.FromResult<IReadOnlyList<EpgGuideChannelRow>>(GuideChannels.ToList());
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
            public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            }

            public async Task<T> ExecuteInTransactionAsync<T>(
                Func<CancellationToken, Task<T>> work,
                CancellationToken cancellationToken = default)
                => await work(cancellationToken);
        }

        private sealed class FakeFetcher : IEpgSourceFetcher
        {
            private readonly object _gate = new();
            private readonly List<string> _calls = [];
            private int _active;
            private int _maxActive;

            public Func<string, CancellationToken, Task<EpgSourceFetchOutcome>> Handler { get; set; } =
                (_, _) => Task.FromResult(Succeeded());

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

            public Harness(
                string environmentName,
                DateTimeOffset start,
                bool enabled,
                int tickSeconds = 60)
            {
                Clock = new ManualTimeProvider(start);
                Repository = new FakeRepository();
                var source = new EpgRefreshSourceRow
                {
                    Id = Guid.NewGuid(),
                    Name = "Scheduler source",
                    Url = "https://scheduler.test/guide.xml",
                    DaysKeep = 7,
                    LastEpgUpdatedAt = null
                };
                Repository.Sources.Add(source);
                Repository.GuideChannels.Add(new EpgGuideChannelRow
                {
                    SourceId = source.Id,
                    ChannelKey = "ch",
                    StreamName = "Scheduler stream",
                    LogoUrl = null,
                    SourceLastEpgUpdatedAt = null
                });

                Fetcher = new FakeFetcher();
                Logger = new RecordingLogger<EpgScheduler>();
                Options = new EpgOptions
                {
                    Enabled = enabled,
                    TickSeconds = tickSeconds,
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
                services.AddScoped<IUnitOfWork>(_ => new FakeUnitOfWork());
                _provider = services.BuildServiceProvider();

                var refresh = new EpgRefreshService(
                    _provider.GetRequiredService<IServiceScopeFactory>(),
                    Fetcher,
                    Clock,
                    Microsoft.Extensions.Options.Options.Create(Options),
                    NullLogger<EpgRefreshService>.Instance);

                Scheduler = new EpgScheduler(
                    Clock,
                    refresh,
                    Microsoft.Extensions.Options.Options.Create(Options),
                    new StubEnvironment(environmentName),
                    Logger);
            }

            public ManualTimeProvider Clock { get; }

            public FakeRepository Repository { get; }

            public FakeFetcher Fetcher { get; }

            public RecordingLogger<EpgScheduler> Logger { get; }

            public EpgOptions Options { get; }

            public EpgScheduler Scheduler { get; }

            public async Task StartAsync()
            {
                await Scheduler.StartAsync(CancellationToken.None);
            }

            public async Task RunTicksAsync(int ticks)
            {
                for (var tick = 0; tick < ticks; tick++)
                {
                    if (!await Clock.WaitForPendingTimerAsync())
                    {
                        return;
                    }

                    Clock.Advance(TimeSpan.FromSeconds(Options.TickSeconds));

                    if (!await Clock.WaitForPendingTimerAsync())
                    {
                        return;
                    }
                }
            }

            public async Task WaitUntilAsync(
                Func<bool> condition,
                CancellationToken cancellationToken)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                    cancellationToken,
                    timeout.Token);

                while (!condition())
                {
                    await Task.Delay(10, linked.Token);
                }
            }

            public async ValueTask DisposeAsync()
            {
                try
                {
                    await Scheduler.StopAsync(CancellationToken.None);
                }
                catch (OperationCanceledException)
                {
                }

                Scheduler.Dispose();
                await _provider.DisposeAsync();
            }
        }

        private sealed class StubEnvironment : IHostEnvironment
        {
            public StubEnvironment(string environmentName) => EnvironmentName = environmentName;

            public string EnvironmentName { get; set; }

            public string ApplicationName { get; set; } = "Fluxy.UnitTests";

            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }

        /// <summary>A clock whose timers the test owns and fires by advancing time.</summary>
        private sealed class ManualTimeProvider : TimeProvider
        {
            private readonly object _gate = new();
            private readonly List<ManualTimer> _timers = [];
            private DateTimeOffset _now;

            public ManualTimeProvider(DateTimeOffset start) => _now = start;

            public override DateTimeOffset GetUtcNow() => _now;

            public override ITimer CreateTimer(
                TimerCallback callback,
                object? state,
                TimeSpan dueTime,
                TimeSpan period)
            {
                var timer = new ManualTimer(this, callback, state);

                if (dueTime != Timeout.InfiniteTimeSpan)
                {
                    timer.DueAt = _now + dueTime;

                    lock (_gate)
                    {
                        _timers.Add(timer);
                    }
                }

                return timer;
            }

            /// <summary>
            /// Completes once a timer is registered - or answers false when the loop has already
            /// finished, which is how the Testing gate's early return is observed.
            /// </summary>
            public async Task<bool> WaitForPendingTimerAsync()
            {
                for (var attempt = 0; attempt < 400; attempt++)
                {
                    lock (_gate)
                    {
                        if (_timers.Count > 0)
                        {
                            return true;
                        }
                    }

                    await Task.Delay(5);
                }

                return false;
            }

            /// <summary>Moves the clock forward and fires every timer that became due.</summary>
            public void Advance(TimeSpan delta)
            {
                List<ManualTimer> due;

                lock (_gate)
                {
                    _now += delta;

                    due = _timers.Where(timer => timer.DueAt <= _now).ToList();

                    foreach (var timer in due)
                    {
                        _timers.Remove(timer);
                    }
                }

                foreach (var timer in due)
                {
                    timer.Fire();
                }
            }

            private void Forget(ManualTimer timer)
            {
                lock (_gate)
                {
                    _timers.Remove(timer);
                }
            }

            private sealed class ManualTimer : ITimer
            {
                private readonly ManualTimeProvider _owner;
                private readonly TimerCallback _callback;
                private readonly object? _state;
                private bool _fired;

                public ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state)
                {
                    _owner = owner;
                    _callback = callback;
                    _state = state;
                }

                public DateTimeOffset DueAt { get; set; }

                public void Fire()
                {
                    if (_fired)
                    {
                        return;
                    }

                    _fired = true;
                    _callback(_state);
                }

                public bool Change(TimeSpan dueTime, TimeSpan period)
                {
                    if (dueTime == Timeout.InfiniteTimeSpan)
                    {
                        _owner.Forget(this);
                        return true;
                    }

                    DueAt = _owner.GetUtcNow() + dueTime;
                    return true;
                }

                public void Dispose()
                {
                    if (_fired)
                    {
                        return;
                    }

                    _fired = true;
                    _owner.Forget(this);
                }

                public ValueTask DisposeAsync()
                {
                    Dispose();
                    return ValueTask.CompletedTask;
                }
            }
        }
    }
}
