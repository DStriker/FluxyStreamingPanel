using System.Net;
using System.Text;
using System.Text.Json;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Content.Enums;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Series.Commands;
using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Vod.Commands;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Repositories;
using Fluxy.IntegrationTests.Infrastructure;
using Fluxy.IntegrationTests.Playlist;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Fluxy.IntegrationTests.Streaming
{
    /// <summary>
    /// Shared helpers for the public stream and reset integration suites: planting typed content,
    /// subscriptions with play tokens and plans, sending public GETs with chosen headers, and
    /// reading connection-log rows.
    /// </summary>
    public abstract class StreamingIntegrationTestBase : PlaylistIntegrationTestBase
    {
        protected const string StreamNotFoundBody =
            "{\"code\":\"stream_not_found\",\"message\":\"There is no playable stream for this request.\"}";

        protected const string RemoteAddress = "203.0.113.5";

        protected StreamingIntegrationTestBase(FluxyFixture fixture)
            : base(fixture)
        {
        }

        protected async Task<Guid> CreateStreamingVideoAsync(
            string name,
            VideoStreamType type,
            IReadOnlyList<string> sources,
            VideoStreamStatus status = VideoStreamStatus.Running,
            IReadOnlyList<string>? files = null,
            IReadOnlyList<Guid>? vodItems = null,
            Guid? seriesId = null,
            Guid? transcodingProfileId = null,
            string? restreamUserAgent = null)
        {
            var ct = TestContext.Current.CancellationToken;
            var categoryId = await CreateCategoryAsync(
                ContentType.VideoStream,
                "V " + name + " " + Guid.NewGuid().ToString("N")[..8]);

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await streams.AddAsync(
                new VideoStreamWrite
                {
                    Name = name,
                    Type = type,
                    Status = status,
                    CategoryId = categoryId,
                    DelayMinutes = 0,
                    ArchiveDays = 0,
                    VodItems = vodItems ?? [],
                    Sources = sources,
                    Files = files ?? [],
                    SeriesId = seriesId,
                    TranscodingProfileId = transcodingProfileId,
                    RestreamUserAgent = restreamUserAgent
                },
                ct);

            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected void EnableFakeFfmpeg()
            => Fixture.Factory.StreamRunner.Availability = FfmpegAvailability.Ok("9.1");

        protected void WriteFakeHlsPackage(Guid streamId, params byte[][] segments)
        {
            using var scope = Fixture.Factory.Services.CreateScope();
            var store = scope.ServiceProvider.GetRequiredService<StreamOutputStore>();
            var hls = store.HlsDirectory(streamId);
            Directory.CreateDirectory(hls);
            var playlist = new StringBuilder("#EXTM3U\n");
            var number = 1;

            foreach (var segment in segments)
            {
                File.WriteAllBytes(Path.Combine(hls, StreamOutputStore.SegmentName(number)), segment);
                playlist.Append("#EXTINF:4.0,\n");
                playlist.Append(StreamOutputStore.SegmentName(number)).Append('\n');
                number++;
            }

            File.WriteAllText(store.PlaylistPath(streamId), playlist.ToString());
        }

        protected async Task<VideoStream?> ReadStreamAsync(Guid streamId)
        {
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IVideoStreamRepository>();
            return await streams.GetAsync(streamId, TestContext.Current.CancellationToken);
        }

        protected static async Task WaitUntilAsync(
            Func<Task<bool>> condition,
            int timeoutMilliseconds = 5000)
        {
            var deadline = DateTimeOffset.UtcNow.AddMilliseconds(timeoutMilliseconds);

            while (DateTimeOffset.UtcNow < deadline)
            {
                if (await condition())
                {
                    return;
                }

                await Task.Delay(20);
            }

            Assert.Fail("Condition was not reached in time.");
        }

        protected async Task<HttpResponseMessage> PostAdminJsonAsync(
            string path,
            object body)
        {
            var csrf = await GetCsrfTokenAsync();
            return await PostJsonAsync(path, body, csrf);
        }

        protected async Task<Guid> CreateStreamingAudioAsync(
            string name,
            AudioStreamType type,
            IReadOnlyList<string> sources,
            AudioStreamStatus status = AudioStreamStatus.Running)
        {
            var ct = TestContext.Current.CancellationToken;
            var categoryId = await CreateCategoryAsync(
                ContentType.AudioStream,
                "A " + name + " " + Guid.NewGuid().ToString("N")[..8]);

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var streams = scope.ServiceProvider.GetRequiredService<IAudioStreamRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await streams.AddAsync(
                new AudioStreamWrite
                {
                    Name = name,
                    Type = type,
                    Status = status,
                    CategoryId = categoryId,
                    Sources = sources
                },
                ct);

            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateStreamingVodAsync(
            string name,
            VodType type,
            string source,
            VodStatus status = VodStatus.Active,
            Guid? transcodingProfileId = null)
        {
            var ct = TestContext.Current.CancellationToken;
            var categoryId = await CreateCategoryAsync(
                ContentType.VideoOnDemand,
                "VOD " + name + " " + Guid.NewGuid().ToString("N")[..8]);

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var videos = scope.ServiceProvider.GetRequiredService<IVodRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await videos.AddAsync(
                new VodItemWrite
                {
                    Name = name,
                    Status = status,
                    Type = type,
                    CategoryId = categoryId,
                    Source = source,
                    Cast = [],
                    Genres = [],
                    TranscodingProfileId = transcodingProfileId
                },
                ct);

            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> CreateStreamingSeriesAsync(
            string name,
            SeriesStatus status = SeriesStatus.Active)
        {
            var ct = TestContext.Current.CancellationToken;
            var categoryId = await CreateCategoryAsync(
                ContentType.Series,
                "S " + name + " " + Guid.NewGuid().ToString("N")[..8]);

            return await CreateSeriesAsync(categoryId, name, status);
        }

        protected async Task<Guid> CreateStreamingEpisodeAsync(
            Guid seriesId,
            int season,
            int episode,
            string? name,
            EpisodeType type,
            string source,
            EpisodeStatus status = EpisodeStatus.Active)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var id = await episodes.AddAsync(
                new EpisodeWrite
                {
                    SeriesId = seriesId,
                    SeasonNumber = season,
                    EpisodeNumber = episode,
                    Name = name,
                    Source = source,
                    Status = status,
                    Type = type
                },
                ct);

            await unitOfWork.SaveChangesAsync(ct);

            return id;
        }

        protected async Task<Guid> SeedStreamingSubscriptionAsync(
            string playlistId,
            IReadOnlyList<Guid> bouquetIds,
            SubscriptionOutputFormat outputFormats = SubscriptionOutputFormat.MpegTs | SubscriptionOutputFormat.Hls,
            DateTimeOffset? expireAt = null,
            int? maxConnections = null,
            bool isTrial = false,
            Guid? tariffPlanId = null,
            string? magMac = null,
            string? playToken = null,
            Guid? ownerId = null,
            Guid? issuerId = null,
            IReadOnlyList<string>? ipWhitelist = null,
            IReadOnlyList<string>? userAgentWhitelist = null,
            bool isCountryLock = false,
            bool isIspLock = false,
            bool isStbLock = false)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var scope = Fixture.Factory.Services.CreateAsyncScope();

            ownerId ??= await TestDataSeeder.CreateUserAsync(
                scope.ServiceProvider,
                "owner-" + playlistId[..12],
                "Password1",
                UserRole.Client,
                cancellationToken: ct);
            issuerId ??= ownerId;

            var id = await TestDataSeeder.CreateSubscriptionAsync(
                scope.ServiceProvider,
                ownerId.Value,
                issuerId.Value,
                ct,
                magMac: magMac,
                expireAt: expireAt,
                isTrial: isTrial,
                maxConnections: maxConnections,
                ipWhitelist: ipWhitelist,
                userAgentWhitelist: userAgentWhitelist,
                outputFormats: outputFormats,
                isIspLock: isIspLock,
                isCountryLock: isCountryLock,
                isStbLock: isStbLock,
                tariffPlanId: tariffPlanId,
                playlistId: playlistId);

            var subscriptions = scope.ServiceProvider.GetRequiredService<ISubscriptionRepository>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            await subscriptions.ReplaceBouquetsAsync(id, bouquetIds, ct);
            await unitOfWork.SaveChangesAsync(ct);

            if (playToken is not null)
            {
                await ExecuteSqlAsync(
                    "update subscriptions set play_token = @token where id = @id",
                    ct,
                    ("@token", playToken),
                    ("@id", id));
            }

            return id;
        }

        protected IDisposable WithOutputReadyTimeout(int seconds)
        {
            var options = Fixture.Factory.Services
                .GetRequiredService<Fluxy.Core.Streaming.Options.StreamingOptions>();
            var previous = options.OutputReadyTimeoutSeconds;
            options.OutputReadyTimeoutSeconds = seconds;
            return new Restore(() => options.OutputReadyTimeoutSeconds = previous);
        }

        private sealed class Restore : IDisposable
        {
            private readonly Action _action;

            public Restore(Action action) => _action = action;

            public void Dispose() => _action();
        }

        protected async Task<HttpResponseMessage> SendStreamAsync(
            string path,
            string remoteAddress = RemoteAddress,
            string? userAgent = "Mozilla/5.0 (Player)",
            string? range = null,
            IReadOnlyDictionary<string, string>? headers = null,
            HttpMethod? method = null,
            CancellationToken cancellationToken = default)
        {
            using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
            request.Headers.TryAddWithoutValidation(
                TestRemoteAddressStartupFilter.HeaderName,
                remoteAddress);

            if (userAgent is not null)
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }

            if (range is not null)
            {
                request.Headers.TryAddWithoutValidation("Range", range);
            }

            if (headers is not null)
            {
                foreach (var pair in headers)
                {
                    request.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
                }
            }

            return await Client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
        }

        protected static async Task<string> ReadBodyAsync(
            HttpResponseMessage response,
            CancellationToken cancellationToken = default)
            => await response.Content.ReadAsStringAsync(cancellationToken);

        protected async Task<IReadOnlyList<ConnectionRow>> ReadConnectionRowsAsync(
            Guid subscriptionId,
            CancellationToken cancellationToken)
        {
            var ct = cancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(
                "select id, stream_kind, stream_id, server_id, ip, user_agent, country_code, isp, " +
                "started_at, ended_at, broadcast_pid from connection_logs where subscription_id = @subscription_id " +
                "order by started_at, id",
                connection);

            command.Parameters.AddWithValue("subscription_id", subscriptionId);

            var rows = new List<ConnectionRow>();
            await using var reader = await command.ExecuteReaderAsync(ct);

            while (await reader.ReadAsync(ct))
            {
                rows.Add(new ConnectionRow(
                    reader.GetGuid(0),
                    (ConnectionStreamKind)reader.GetInt16(1),
                    reader.GetGuid(2),
                    reader.IsDBNull(3) ? null : reader.GetGuid(3),
                    reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.GetFieldValue<DateTimeOffset>(8),
                    reader.IsDBNull(9) ? null : reader.GetFieldValue<DateTimeOffset>(9),
                    reader.IsDBNull(10) ? null : reader.GetInt32(10)));
            }

            return rows;
        }

        protected async Task<int> CountStreamProblemsAsync(Guid videoStreamId)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(
                "select count(*) from stream_problems where stream_id = @stream_id",
                connection);

            command.Parameters.AddWithValue("stream_id", videoStreamId);

            return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        }

        protected async Task<int> CountAllStreamProblemsAsync()
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(
                "select count(*) from stream_problems",
                connection);

            return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        }

        protected async Task<int> CountConnectionRowsAsync(Guid subscriptionId)
        {
            var ct = TestContext.Current.CancellationToken;
            await using var connection = await Fixture.OpenConnectionAsync();
            await using var command = new NpgsqlCommand(
                "select count(*) from connection_logs where subscription_id = @subscription_id",
                connection);

            command.Parameters.AddWithValue("subscription_id", subscriptionId);

            return Convert.ToInt32(await command.ExecuteScalarAsync(ct));
        }
    }
}

