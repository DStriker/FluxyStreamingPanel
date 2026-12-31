using Fluxy.Application.Epg.Services;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Outcomes;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Epg.Utils;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Settings.ReadModels;
using Fluxy.UnitTests.Settings;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The guide service: playlist format and status gating before any cache or guide read, the
    /// cache key and distinct exact mappings, cached reuse, the empty guide, and failure and
    /// cancellation propagation.
    /// </summary>
    public sealed class EpgGuideServiceTests
    {
        private const string PlaylistId = "0123456789abcdef0123456789abcdef";
        private const string DefaultServiceName = "Fluxy Streaming panel";
        private static readonly Guid SourceA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        private static readonly Guid SourceB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");
        private static readonly DateTimeOffset Now =
            new(2026, 12, 25, 12, 0, 0, TimeSpan.Zero);

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("0123456789abcdef")]
        [InlineData("0123456789abcdef0123456789abcdef0")]
        [InlineData("0123456789ABCDEF0123456789abcdef")]
        [InlineData("0123456789abcdef0123456789abcdeg")]
        public async Task AMalformedPlaylistNeverTouchesTheRepositoryOrCache(string playlistId)
        {
            var repository = new FakeRepository();
            var cache = new FakeCache();
            var service = Build(repository, cache);

            var outcome = await service.GetGuideAsync(playlistId, TestContext.Current.CancellationToken);

            Assert.Equal(EpgGuideAction.NotFound, outcome.Action);
            Assert.Null(outcome.Xml);
            Assert.Equal(0, repository.AccessCalls);
            Assert.Equal(0, repository.ChannelCalls);
            Assert.Empty(cache.KeysRequested);
        }

        [Fact]
        public async Task UnknownExpiredAndBlockedPlaylistsAllRefuseBeforeChannelsOrCache()
        {
            var repository = new FakeRepository { Access = null };
            var cache = new FakeCache();
            var service = Build(repository, cache);

            var unknown = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.NotFound, unknown.Action);
            Assert.Equal(1, repository.AccessCalls);
            Assert.Equal(0, repository.ChannelCalls);
            Assert.Empty(cache.KeysRequested);

            repository = new FakeRepository
            {
                Access = new EpgPlaylistAccessRow
                {
                    ExpireAt = Now,
                    OwnerBlocked = false,
                    EffectiveTrial = false
                }
            };
            cache = new FakeCache();
            service = Build(repository, cache);

            var expired = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.NotFound, expired.Action);
            Assert.Equal(0, repository.ChannelCalls);
            Assert.Empty(cache.KeysRequested);

            repository = new FakeRepository
            {
                Access = new EpgPlaylistAccessRow
                {
                    ExpireAt = Now.AddYears(1),
                    OwnerBlocked = true,
                    EffectiveTrial = true
                }
            };
            cache = new FakeCache();
            service = Build(repository, cache);

            var blocked = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.NotFound, blocked.Action);
            Assert.Null(blocked.Xml);
            Assert.Equal(0, repository.ChannelCalls);
            Assert.Empty(cache.KeysRequested);
        }

        [Fact]
        public async Task ActiveAndTrialPlaylistsAreServedAndExpiryUsesTheInjectedClock()
        {
            var repository = new FakeRepository
            {
                Access = new EpgPlaylistAccessRow
                {
                    ExpireAt = Now.AddSeconds(1),
                    OwnerBlocked = false,
                    EffectiveTrial = false
                },
                Channels =
                [
                    Row(SourceA, "ch-one", "Alpha")
                ]
            };
            var cache = new FakeCache();
            var clock = new FakeTimeProvider(Now);
            var service = new EpgGuideService(
                repository,
                cache,
                new FakeSettings(),
                new EpgChannelIdResolver(),
                clock);

            var active = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.Served, active.Action);
            Assert.NotNull(active.Xml);

            clock.Advance(TimeSpan.FromSeconds(1));

            var expired = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.NotFound, expired.Action);
            Assert.Null(expired.Xml);

            repository.Access = new EpgPlaylistAccessRow
            {
                ExpireAt = Now.AddYears(1),
                OwnerBlocked = false,
                EffectiveTrial = true
            };
            cache = new FakeCache();
            service = Build(repository, cache);

            var trial = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.Served, trial.Action);
            Assert.NotNull(trial.Xml);
        }

        [Fact]
        public async Task RenamingThePanelServiceNameChangesTheCacheKeyAndGeneratedXml()
        {
            var repository = new FakeRepository
            {
                Access = ActiveAccess(),
                Channels = [Row(SourceA, "ch", "Alpha")],
                Programmes = [Programme(SourceA, "ch", "Show")]
            };
            var cache = new FakeCache();
            var settings = new FakeSettings();
            var service = Build(repository, cache, settings);

            var first = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.Served, first.Action);
            Assert.Equal(DefaultServiceName, settings.ApplicationSnapshot.ServiceName);
            Assert.Contains(
                "<tv generator-info-name=\"Fluxy Streaming panel\">",
                first.Xml,
                StringComparison.Ordinal);

            const string renamed = "Renamed & <Panel>";
            settings.SetServiceName(renamed);

            var second = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.Served, second.Action);
            Assert.Contains(
                "<tv generator-info-name=\"Renamed &amp; &lt;Panel&gt;\">",
                second.Xml,
                StringComparison.Ordinal);
            Assert.Contains("Show", second.Xml, StringComparison.Ordinal);

            var expectedFirstKey = EpgGuideService.CacheKeyPrefix +
                EpgGuideFingerprint.Compute(repository.Channels, DefaultServiceName);
            var expectedSecondKey = EpgGuideService.CacheKeyPrefix +
                EpgGuideFingerprint.Compute(repository.Channels, renamed);
            Assert.NotEqual(expectedFirstKey, expectedSecondKey);
            Assert.Equal([expectedFirstKey, expectedSecondKey], cache.KeysRequested);
            Assert.Equal(2, cache.BuildCalls);
            Assert.Equal(first.Xml, cache.Store[expectedFirstKey]);
            Assert.Equal(second.Xml, cache.Store[expectedSecondKey]);
        }

        [Fact]
        public async Task SettingsAreReadOncePerAllowedRequestAndNeverBeforePlaylistAdmission()
        {
            var repository = new FakeRepository
            {
                Access = null,
                Channels = [Row(SourceA, "ch", "Alpha")]
            };
            var cache = new FakeCache();
            var settings = new FakeSettings();
            var service = Build(repository, cache, settings);

            var malformed = await service.GetGuideAsync("not-a-playlist", TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.NotFound, malformed.Action);
            Assert.Equal(0, settings.ApplicationReads);

            var unknown = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.NotFound, unknown.Action);
            Assert.Equal(0, settings.ApplicationReads);
            Assert.Empty(cache.KeysRequested);

            repository.Access = ActiveAccess();

            var served = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.Served, served.Action);
            Assert.Equal(1, settings.ApplicationReads);
            Assert.Equal(1, cache.BuildCalls);

            var cached = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);
            Assert.Equal(EpgGuideAction.Served, cached.Action);
            Assert.Equal(2, settings.ApplicationReads);
            Assert.Equal(1, cache.BuildCalls);
        }

        [Fact]
        public async Task AnAllowedRequestUsesTheFingerprintKeyExactMappingsAndWriterOutput()
        {
            var repository = new FakeRepository
            {
                Access = ActiveAccess(),
                Channels =
                [
                    Row(SourceA, "shared", "Alpha", "https://logo/a.png"),
                    Row(SourceA, "shared", "Beta", null),
                    Row(SourceB, "shared", "Gamma", null),
                    Row(SourceB, "only-b", "Delta", null)
                ],
                Programmes =
                [
                    Programme(SourceA, "shared", "A shared"),
                    Programme(SourceB, "shared", "B shared")
                ]
            };
            var cache = new FakeCache();
            var service = Build(repository, cache);

            var outcome = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);

            Assert.Equal(EpgGuideAction.Served, outcome.Action);
            Assert.NotNull(outcome.Xml);
            Assert.Contains(
                $"<channel id=\"{EpgChannelId.For(SourceA, "shared")}\">",
                outcome.Xml,
                StringComparison.Ordinal);
            Assert.Contains(
                $"<channel id=\"{EpgChannelId.For(SourceB, "shared")}\">",
                outcome.Xml,
                StringComparison.Ordinal);
            Assert.DoesNotContain("<channel id=\"shared\">", outcome.Xml, StringComparison.Ordinal);
            Assert.Contains("A shared", outcome.Xml);
            Assert.Contains("B shared", outcome.Xml);

            var expectedKey = EpgGuideService.CacheKeyPrefix +
                EpgGuideFingerprint.Compute(repository.Channels, DefaultServiceName);
            Assert.Equal(expectedKey, Assert.Single(cache.KeysRequested));

            Assert.Equal(1, repository.ProgrammeCalls);
            Assert.NotNull(repository.LastMappings);

            var pairs = repository.LastMappings!
                .Select(mapping => (mapping.SourceId, mapping.ChannelId))
                .OrderBy(pair => pair.SourceId)
                .ThenBy(pair => pair.ChannelId, StringComparer.Ordinal)
                .ToList();

            Assert.Equal(
                new[] { (SourceA, "shared"), (SourceB, "only-b"), (SourceB, "shared") },
                pairs);
            Assert.Equal(expectedKey, cache.Store.Keys.Single());

            var second = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);

            Assert.Equal(outcome.Xml, second.Xml);
            Assert.Equal(1, cache.BuildCalls);
            Assert.Equal(1, repository.ProgrammeCalls);
            Assert.Equal(2, repository.ChannelCalls);
            Assert.Equal(2, repository.AccessCalls);
        }

        [Fact]
        public async Task AnEmptyChannelSelectionBuildsTheEmptyGuideWithoutAProgrammeQuery()
        {
            var repository = new FakeRepository
            {
                Access = ActiveAccess(),
                Channels = []
            };
            var cache = new FakeCache();
            var service = Build(repository, cache);

            var outcome = await service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken);

            Assert.Equal(EpgGuideAction.Served, outcome.Action);
            Assert.NotNull(outcome.Xml);
            Assert.Contains("<tv generator-info-name=\"Fluxy Streaming panel\" />", outcome.Xml);
            Assert.Equal("fluxy:epg:v2:guide:", EpgGuideService.CacheKeyPrefix);
            Assert.Equal(0, repository.ProgrammeCalls);
            Assert.Equal(
                EpgGuideService.CacheKeyPrefix + EpgGuideFingerprint.Compute([], DefaultServiceName),
                Assert.Single(cache.KeysRequested));
        }

        [Fact]
        public async Task BuilderAndCacheExceptionsPropagate()
        {
            var repository = new FakeRepository
            {
                Access = ActiveAccess(),
                Channels = [Row(SourceA, "ch", "Alpha")],
                ProgrammesException = new InvalidOperationException("programme read failed")
            };
            var cache = new FakeCache();
            var service = Build(repository, cache);

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken));

            Assert.Equal("programme read failed", failure.Message);

            repository.ProgrammesException = null;
            cache = new FakeCache { ThrowOnGet = true };
            service = Build(repository, cache);

            var cacheFailure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.GetGuideAsync(PlaylistId, TestContext.Current.CancellationToken));

            Assert.Equal("cache failure", cacheFailure.Message);
        }

        [Fact]
        public async Task CallerCancellationPropagatesFromAccessAndBuilder()
        {
            using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                TestContext.Current.CancellationToken);
            cancellation.Cancel();

            var repository = new FakeRepository { Access = ActiveAccess() };
            var service = Build(repository, new FakeCache());

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                service.GetGuideAsync(PlaylistId, cancellation.Token));

            Assert.Equal(0, repository.ChannelCalls);
        }

        private static EpgGuideService Build(
            FakeRepository repository,
            FakeCache cache,
            FakeSettings? settings = null)
            => new(
                repository,
                cache,
                settings ?? new FakeSettings(),
                new EpgChannelIdResolver(),
                new FakeTimeProvider(Now));

        private static EpgPlaylistAccessRow ActiveAccess()
            => new()
            {
                ExpireAt = null,
                OwnerBlocked = false,
                EffectiveTrial = false
            };

        private static EpgGuideChannelRow Row(
            Guid sourceId,
            string channelKey,
            string streamName,
            string? logoUrl = null)
            => new()
            {
                SourceId = sourceId,
                ChannelKey = channelKey,
                StreamName = streamName,
                LogoUrl = logoUrl,
                SourceLastEpgUpdatedAt = Now
            };

        private static EpgData Programme(Guid sourceId, string channelId, string title)
            => new()
            {
                Id = Guid.NewGuid(),
                SourceId = sourceId,
                ChannelId = channelId,
                Title = title,
                Language = null,
                StartDate = Now,
                EndDate = Now.AddHours(1),
                Description = null
            };

        private sealed class FakeSettings : ISettingsSnapshotProvider
        {
            private ApplicationSettingsSnapshot _application =
                FakeSettingsSnapshotProvider.DefaultApplication();

            public ApplicationSettingsSnapshot ApplicationSnapshot
            {
                get
                {
                    ApplicationReads++;
                    return _application;
                }
            }

            public int ApplicationReads { get; private set; }

            public MagSettingsSnapshot MagSnapshot { get; } = FakeSettingsSnapshotProvider.DefaultMag();

            public void SetServiceName(string serviceName)
                => _application = _application with { ServiceName = serviceName };

            public Task ReloadAsync(CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }

        private sealed class FakeRepository : IEpgDataRepository
        {
            public EpgPlaylistAccessRow? Access { get; set; }

            public IReadOnlyList<EpgGuideChannelRow> Channels { get; set; } = [];

            public IReadOnlyList<EpgData> Programmes { get; set; } = [];

            public Exception? ProgrammesException { get; set; }

            public int AccessCalls { get; private set; }

            public int ChannelCalls { get; private set; }

            public int ProgrammeCalls { get; private set; }

            public IReadOnlyCollection<EpgGuideMapping>? LastMappings { get; private set; }

            public Task<IReadOnlyList<EpgRefreshSourceRow>> ListRefreshTargetsAsync(
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task ReplaceForSourceAsync(
                Guid sourceId,
                IReadOnlyList<EpgData> programmes,
                DateTimeOffset refreshedAt,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> PruneAsync(
                Guid sourceId,
                DateTimeOffset cutoff,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> PruneUnusedAsync(
                Guid sourceId,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<int> ClearRawDataAsync(
                Guid sourceId,
                CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<IReadOnlyList<EpgGuideChannelRow>> ListGuideChannelsAsync(
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ChannelCalls++;
                return Task.FromResult(Channels);
            }

            public Task<IReadOnlyList<EpgData>> ListProgrammesAsync(
                IReadOnlyCollection<EpgGuideMapping> mappings,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                ProgrammeCalls++;
                LastMappings = mappings.ToList();

                if (ProgrammesException is { } exception)
                {
                    throw exception;
                }

                return Task.FromResult(Programmes);
            }

            public Task<EpgPlaylistAccessRow?> GetPlaylistAccessAsync(
                string playlistId,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                AccessCalls++;
                return Task.FromResult(Access);
            }

            public Task<EpgData?> FindProgrammeAtAsync(
                Guid sourceId,
                string channelKey,
                DateTimeOffset instant,
                CancellationToken cancellationToken = default)
                => Task.FromResult<EpgData?>(null);
        }

        private sealed class FakeCache : IEpgGuideCache
        {
            public Dictionary<string, string> Store { get; } = new(StringComparer.Ordinal);

            public List<string> KeysRequested { get; } = [];

            public int BuildCalls { get; private set; }

            public bool ThrowOnGet { get; init; }

            public async Task<string> GetOrAddAsync(
                string key,
                Func<CancellationToken, Task<string>> build,
                CancellationToken cancellationToken = default)
            {
                cancellationToken.ThrowIfCancellationRequested();
                KeysRequested.Add(key);

                if (ThrowOnGet)
                {
                    throw new InvalidOperationException("cache failure");
                }

                if (Store.TryGetValue(key, out var cached))
                {
                    return cached;
                }

                BuildCalls++;
                var value = await build(cancellationToken);
                Store[key] = value;

                return value;
            }
        }
    }
}

