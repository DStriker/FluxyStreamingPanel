using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Models;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Transcoding.Models;
using Fluxy.Core.Transcoding.ReadModels;
using Fluxy.Core.Transcoding.Repositories;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Models;
using Fluxy.Core.Vod.ReadModels;
using Fluxy.Core.Vod.Repositories;
using Fluxy.Core.Vod.Rows;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class StreamProcessSpecBuilderTests : IDisposable
    {
        private readonly string _root;
        private readonly VodFake _vods = new();
        private readonly EpisodeFake _episodes = new();
        private readonly SeriesFake _series = new();
        private readonly ProfileFake _profiles = new();
        private readonly StreamOutputStore _output;
        private readonly StreamProcessSpecBuilder _builder;

        public StreamProcessSpecBuilderTests()
        {
            _root = Path.Combine(Path.GetTempPath(), "fluxy-spec-builder-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_root);
            var options = new StreamingOptions { OutputRoot = Path.Combine(_root, "out") };
            _output = new StreamOutputStore(options);
            _builder = new StreamProcessSpecBuilder(
                _vods,
                _episodes,
                _series,
                _profiles,
                _output,
                options,
                new FakeEnvironment(_root));
        }

        public void Dispose()
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }

        private static VideoStream Stream(
            VideoStreamType type,
            IReadOnlyList<string>? sources = null,
            IReadOnlyList<string>? files = null,
            IReadOnlyList<Guid>? vodItems = null,
            Guid? seriesId = null,
            Guid? profileId = null) => new()
        {
            Id = Guid.NewGuid(),
            Name = "S",
            Status = VideoStreamStatus.Running,
            Type = type,
            CategoryId = Guid.NewGuid(),
            CategoryName = "C",
            DelayMinutes = 0,
            ArchiveDays = 0,
            Sources = sources ?? [],
            Files = files ?? [],
            VodItems = vodItems ?? [],
            SeriesId = seriesId,
            TranscodingProfileId = profileId
        };

        [Fact]
        public async Task PermanentFiltersInvalidSourcesKeepingOrder()
        {
            var stream = Stream(
                VideoStreamType.Permanent,
                sources:
                [
                    "https://cdn.example/one.ts",
                    "ftp://bad.example/x",
                    "udp://239.0.0.1:1234",
                    "udp://hostname:1234",
                    "https://cdn.example/two.ts\r\n"
                ]);

            var plan = await _builder.BuildPlanAsync(stream, TestContext.Current.CancellationToken);

            Assert.False(plan.IsPlaylist);
            Assert.Equal(["https://cdn.example/one.ts", "udp://239.0.0.1:1234"], plan.Sources);

            var spec = _builder.BuildPermanentAttemptSpec(stream, plan, 1);
            Assert.Equal(_output.StreamDirectory(stream.Id), spec.WorkingDirectory);
            Assert.Equal(_output.StreamDirectory(stream.Id), spec.OutputMarker);
            Assert.Contains("udp://239.0.0.1:1234", spec.Arguments);
            Assert.True(Directory.Exists(_output.HlsDirectory(stream.Id)));
        }

        [Fact]
        public async Task VodPlaylistUsesActiveExistingItemsInStoredOrderAndEscapesConcat()
        {
            var activeOne = Guid.NewGuid();
            var missing = Guid.NewGuid();
            var inactive = Guid.NewGuid();
            var activeTwo = Guid.NewGuid();
            _vods.Items[activeOne] = Item(activeOne, "https://cdn.example/a.mp4", VodStatus.Active);
            _vods.Items[inactive] = Item(inactive, "https://cdn.example/off.mp4", VodStatus.Inactive);
            _vods.Items[activeTwo] = Item(activeTwo, "https://cdn.example/it's.mp4", VodStatus.Active);
            var stream = Stream(
                VideoStreamType.VodPlaylist,
                vodItems: [activeOne, missing, inactive, activeTwo]);

            var plan = await _builder.BuildPlanAsync(stream, TestContext.Current.CancellationToken);

            Assert.True(plan.IsPlaylist);
            Assert.Equal(["https://cdn.example/a.mp4", "https://cdn.example/it's.mp4"], plan.PlaylistEntries);
            var spec = _builder.BuildPlaylistSpec(stream, plan);
            Assert.NotNull(spec);
            Assert.Contains("-stream_loop", spec!.Arguments);
            Assert.Contains("-1", spec.Arguments);
            var list = await File.ReadAllTextAsync(_output.ConcatListPath(stream.Id), TestContext.Current.CancellationToken);
            Assert.Contains("file 'https://cdn.example/it'\\''s.mp4'", list);
        }

        [Fact]
        public async Task FilePlaylistUsesReadableLocalFilesInOrderAndSkipsUrlsAndMissing()
        {
            File.WriteAllBytes(Path.Combine(_root, "it's.mp4"), [1]);
            File.WriteAllBytes(Path.Combine(_root, "b.mkv"), [2]);
            var stream = Stream(
                VideoStreamType.FilePlaylist,
                files: ["it's.mp4", "missing.mp4", "https://cdn.example/not-a-path.mp4", "b.mkv"]);

            var plan = await _builder.BuildPlanAsync(stream, TestContext.Current.CancellationToken);

            Assert.Equal(
                [Path.Combine(_root, "it's.mp4"), Path.Combine(_root, "b.mkv")],
                plan.PlaylistEntries);
            _builder.BuildPlaylistSpec(stream, plan);
            var list = await File.ReadAllTextAsync(_output.ConcatListPath(stream.Id), TestContext.Current.CancellationToken);
            Assert.Contains("file '" + Path.Combine(_root, "it's.mp4").Replace("'", "'\\''") + "'", list);
            Assert.True(
                list.IndexOf("'\\''s.mp4'", StringComparison.Ordinal)
                < list.IndexOf(Path.Combine(_root, "b.mkv"), StringComparison.Ordinal));
        }

        [Fact]
        public async Task OnlineSeriesUsesActiveEpisodesOfActiveSeriesInSeasonEpisodeIdOrder()
        {
            var seriesId = Guid.NewGuid();
            _series.Items[seriesId] = new SeriesDetail
            {
                Id = seriesId,
                Name = "Show",
                Status = SeriesStatus.Active,
                CategoryId = Guid.NewGuid(),
                CategoryName = "Drama",
                Cast = [],
                Genres = [],
                SeasonsCount = 2,
                EpisodesCount = 4
            };
            var e3 = Episode(seriesId, 2, 1, EpisodeStatus.Active, "https://cdn.example/s2e1.mp4");
            var e2 = Episode(seriesId, 1, 2, EpisodeStatus.Active, "https://cdn.example/s1e2.mp4");
            var e1 = Episode(seriesId, 1, 1, EpisodeStatus.Active, "https://cdn.example/s1e1.mp4");
            var inactive = Episode(seriesId, 1, 3, EpisodeStatus.Inactive, "https://cdn.example/off.mp4");
            _episodes.Episodes[seriesId] = [e3, inactive, e2, e1];
            var stream = Stream(VideoStreamType.OnlineSeries, seriesId: seriesId);

            var plan = await _builder.BuildPlanAsync(stream, TestContext.Current.CancellationToken);

            Assert.Equal(
                ["https://cdn.example/s1e1.mp4", "https://cdn.example/s1e2.mp4", "https://cdn.example/s2e1.mp4"],
                plan.PlaylistEntries);

            _series.Items[seriesId] = _series.Items[seriesId] with { Status = SeriesStatus.Inactive };
            var inactiveSeries = await _builder.BuildPlanAsync(stream, TestContext.Current.CancellationToken);
            Assert.Empty(inactiveSeries.PlaylistEntries);
            Assert.Null(_builder.BuildPlaylistSpec(stream, inactiveSeries));
        }

        [Fact]
        public async Task ProfileIsLoadedAndRestreamAppliedToPermanentSpec()
        {
            var profileId = Guid.NewGuid();
            _profiles.Items[profileId] = new TranscodingProfile
            {
                Id = profileId,
                Name = "Transcode",
                VideoCodec = Fluxy.Core.Transcoding.Enums.VideoCodec.Libx264,
                AudioCodec = Fluxy.Core.Transcoding.Enums.AudioCodec.Copy,
                Preset = Fluxy.Core.Transcoding.Enums.TranscodingPreset.Default,
                CreatedAt = DateTimeOffset.UnixEpoch,
                UpdatedAt = DateTimeOffset.UnixEpoch
            };
            var stream = Stream(VideoStreamType.Permanent, ["https://cdn.example/live.ts"], profileId: profileId) with
            {
                RestreamUserAgent = "Agent/1"
            };

            var plan = await _builder.BuildPlanAsync(stream, TestContext.Current.CancellationToken);
            Assert.Equal(profileId, plan.Profile!.Id);
            var spec = _builder.BuildPermanentAttemptSpec(stream, plan, 0);
            Assert.Contains("-c:v", spec.Arguments);
            Assert.Contains("libx264", spec.Arguments);
            Assert.Contains("-user_agent", spec.Arguments);
            Assert.Contains("Agent/1", spec.Arguments);
        }

        private static VodItem Item(Guid id, string source, VodStatus status) => new()
        {
            Id = id,
            Name = "V",
            Status = status,
            Type = VodType.Relay,
            CategoryId = Guid.NewGuid(),
            CategoryName = "VOD",
            Source = source,
            Cast = [],
            Genres = []
        };

        private static Episode Episode(Guid seriesId, int season, int number, EpisodeStatus status, string source) => new()
        {
            Id = Guid.NewGuid(),
            SeriesId = seriesId,
            SeasonNumber = season,
            EpisodeNumber = number,
            Source = source,
            Status = status,
            Type = EpisodeType.Relay
        };

        private sealed class FakeEnvironment : IHostEnvironment
        {
            public FakeEnvironment(string root) => ContentRootPath = root;

            public string EnvironmentName { get; set; } = "Testing";

            public string ApplicationName { get; set; } = "Fluxy.Tests";

            public string ContentRootPath { get; set; }

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }

        private sealed class VodFake : IVodRepository
        {
            public Dictionary<Guid, VodItem> Items { get; } = [];

            public Task<VodItem?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Items.TryGetValue(id, out var item) ? item : null);

            public Task<VodPage> GetPageAsync(int page, int pageSize, string? search, Guid? categoryId, VodStatus? status, VodType? type, Fluxy.Core.Vod.Enums.VodSortField sortBy, Fluxy.Core.Vod.Enums.VodSortOrder sortOrder, CancellationToken cancellationToken = default)
                => throw new NotSupportedException();

            public Task<VodItem?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> CategoryIsUsableAsync(Guid categoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlySet<Guid>> GetExistingIdsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNameTakenAsync(string name, Guid categoryId, Guid? exceptItem, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<VodImportRow>> GetImportRowsAsync(Guid categoryId, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Vod.Commands.VodItemWrite item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<Guid>> AddRangeAsync(IReadOnlyList<Core.Vod.Commands.VodItemWrite> items, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid id, Core.Vod.Commands.VodItemWrite item, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<VodStatus?> SetStatusAsync(Guid id, VodStatus status, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SwitchPlaybackIfUnchangedAsync(Guid id, string expectedSource, Guid? expectedProfileId, string newSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class EpisodeFake : IEpisodeRepository
        {
            public Dictionary<Guid, List<Episode>> Episodes { get; } = [];

            public Task<IReadOnlyList<Episode>> GetActiveForSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
                => Task.FromResult<IReadOnlyList<Episode>>(
                    Episodes.TryGetValue(seriesId, out var list)
                        ? list.Where(episode => episode.Status == EpisodeStatus.Active)
                            .OrderBy(episode => episode.SeasonNumber)
                            .ThenBy(episode => episode.EpisodeNumber)
                            .ThenBy(episode => episode.Id)
                            .ToList()
                        : []);

            public Task<Core.Series.ReadModels.EpisodePage> GetPageAsync(Guid seriesId, int page, int pageSize, string? search, int? seasonNumber, EpisodeStatus? status, EpisodeType? type, EpisodeSortField sortBy, EpisodeSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Core.Series.ReadModels.ResellerEpisodePage> GetResellerPageAsync(Guid seriesId, int page, int pageSize, string? search, int? seasonNumber, EpisodeStatus? status, EpisodeType? type, EpisodeSortField sortBy, EpisodeSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Core.Series.ReadModels.ClientEpisodePage> GetClientPageAsync(Guid seriesId, int page, int pageSize, string? search, EpisodeSortField sortBy, EpisodeSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Episode?> GetAsync(Guid seriesId, Guid episodeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Episode?> FindForUpdateAsync(Guid seriesId, Guid episodeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SeasonExistsAsync(Guid seriesId, int seasonNumber, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNumberTakenAsync(Guid seriesId, int seasonNumber, int episodeNumber, Guid? exceptEpisode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Series.Commands.EpisodeWrite episode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task AddRangeAsync(IReadOnlyList<Core.Series.Commands.EpisodeWrite> episodes, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid seriesId, Guid episodeId, Core.Series.Commands.EpisodeWrite episode, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid seriesId, Guid episodeId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> SwitchPlaybackIfUnchangedAsync(Guid seriesId, Guid episodeId, string expectedSource, Guid? expectedProfileId, string newSource, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class SeriesFake : ISeriesRepository
        {
            public Dictionary<Guid, SeriesDetail> Items { get; } = [];

            public Task<SeriesDetail?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Items.TryGetValue(id, out var item) ? item : null);

            public Task<SeriesPage> GetPageAsync(int page, int pageSize, string? search, Guid? categoryId, SeriesStatus? status, SeriesSortField sortBy, SeriesSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<ClientSeriesItem?> GetActiveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<SeriesItem?> FindForUpdateAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> CategoryIsUsableAsync(Guid categoryId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNameTakenAsync(string name, Guid categoryId, Guid? exceptSeries, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Series.Commands.SeriesWrite series, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid id, Core.Series.Commands.SeriesWrite series, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }

        private sealed class ProfileFake : ITranscodingProfileRepository
        {
            public Dictionary<Guid, TranscodingProfile> Items { get; } = [];

            public Task<TranscodingProfile?> GetAsync(Guid id, CancellationToken cancellationToken = default)
                => Task.FromResult(Items.TryGetValue(id, out var item) ? item : null);

            public Task<TranscodingProfilePage> GetPageAsync(int page, int pageSize, string? search, Fluxy.Core.Transcoding.Enums.TranscodingProfileSortField sortBy, Fluxy.Core.Transcoding.Enums.TranscodingProfileSortOrder sortOrder, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<IReadOnlyList<TranscodingProfileOption>> GetOptionsAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> IsNameTakenAsync(string name, Guid? exceptProfile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> ExistsAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<int> CountReferencesAsync(Guid profileId, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<Guid> AddAsync(Core.Transcoding.Commands.TranscodingProfileWrite profile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> UpdateAsync(Guid id, Core.Transcoding.Commands.TranscodingProfileWrite profile, CancellationToken cancellationToken = default) => throw new NotSupportedException();
            public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        }
    }
}
