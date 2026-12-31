using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Series.Repositories;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Transcoding.Models;
using Fluxy.Core.Transcoding.Repositories;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Repositories;
using Fluxy.Core.Vod.Utils;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// Executes one VOD or episode transcode job: acquires the source, runs ffmpeg to a per-run
    /// temp output, moves the output under the managed output root, then conditionally switches
    /// the catalogue row only when its source and transcoding profile are unchanged.
    /// </summary>
    public sealed class TranscodeJobExecutor
    {
        private readonly IStreamProcessRunner _runner;
        private readonly ITranscodeSourceAcquirer _acquirer;
        private readonly StreamOutputStore _output;
        private readonly StreamingOptions _options;
        private readonly IHostEnvironment _environment;
        private readonly IServiceScopeFactory _scopes;
        private readonly ILogger<TranscodeJobExecutor> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="TranscodeJobExecutor"/> class.
        /// </summary>
        public TranscodeJobExecutor(
            IStreamProcessRunner runner,
            ITranscodeSourceAcquirer acquirer,
            StreamOutputStore output,
            StreamingOptions options,
            IHostEnvironment environment,
            IServiceScopeFactory scopes,
            ILogger<TranscodeJobExecutor> logger)
        {
            _runner = runner;
            _acquirer = acquirer;
            _output = output;
            _options = options;
            _environment = environment;
            _scopes = scopes;
            _logger = logger;
        }

        /// <summary>Executes one VOD item transcode job.</summary>
        public async Task ExecuteVodAsync(
            Guid vodId,
            VodTranscodeFormat format,
            TranscodeJobHandle handle,
            CancellationToken cancellationToken)
        {
            var runId = Guid.NewGuid();
            var runDirectory = _output.TranscodeRunDirectory(runId);
            string? finalPath = null;

            try
            {
                Directory.CreateDirectory(runDirectory);

                Core.Vod.Models.VodItem? item;

                await using (var scope = _scopes.CreateAsyncScope())
                {
                    var vods = scope.ServiceProvider.GetRequiredService<IVodRepository>();
                    item = await vods.GetAsync(vodId, cancellationToken);
                }

                if (item is null)
                {
                    handle.MarkFailed(TranscodeJobErrorCodes.SourceChanged);
                    return;
                }

                var expectedSource = item.Source;
                var expectedProfileId = item.TranscodingProfileId;

                TranscodingProfile? profile = null;

                if (expectedProfileId is { } profileId)
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var profiles = scope.ServiceProvider.GetRequiredService<ITranscodingProfileRepository>();
                    profile = await profiles.GetAsync(profileId, cancellationToken);

                    if (profile is null)
                    {
                        handle.MarkFailed(TranscodeJobErrorCodes.SourceChanged);
                        return;
                    }
                }

                var acquired = await _acquirer.AcquireAsync(expectedSource, runDirectory, cancellationToken);

                if (!acquired.Succeeded || acquired.InputPath is null)
                {
                    handle.MarkFailed(acquired.FailureCode ?? TranscodeJobErrorCodes.SourceUnavailable);
                    return;
                }

                var extension = FfmpegArgumentBuilder.ExtensionOf(format);
                var tempOutput = Path.Combine(runDirectory, $"output.{extension}");
                var completed = await RunFfmpegAsync(
                    profile,
                    acquired.InputPath,
                    tempOutput,
                    format,
                    runDirectory,
                    handle,
                    cancellationToken);

                if (!completed)
                {
                    return;
                }

                finalPath = _output.TranscodeOutputPath(isEpisode: false, vodId, runId, extension);
                Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);

                try
                {
                    File.Move(tempOutput, finalPath, overwrite: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(
                        "Moving the VOD transcode output for item {VodId} failed ({ErrorType}).",
                        vodId,
                        exception.GetType().Name);
                    handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                    return;
                }

                bool switched;

                try
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var vods = scope.ServiceProvider.GetRequiredService<IVodRepository>();
                    switched = await vods.SwitchPlaybackIfUnchangedAsync(
                        vodId,
                        expectedSource,
                        expectedProfileId,
                        finalPath,
                        CancellationToken.None);
                }
                catch (Exception exception)
                {
                    DeleteQuietly(finalPath);
                    _logger.LogWarning(
                        "Switching VOD item {VodId} to its transcode output failed ({ErrorType}).",
                        vodId,
                        exception.GetType().Name);
                    handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                    return;
                }

                if (!switched)
                {
                    DeleteQuietly(finalPath);
                    finalPath = null;
                    handle.MarkFailed(TranscodeJobErrorCodes.SourceChanged);
                    return;
                }

                if (_output.IsManagedTranscodeOutput(expectedSource, isEpisode: false, vodId)
                    && !string.Equals(expectedSource, finalPath, StringComparison.OrdinalIgnoreCase))
                {
                    DeleteQuietly(expectedSource);
                }

                finalPath = null;
                handle.MarkSucceeded();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (finalPath is not null)
                {
                    DeleteQuietly(finalPath);
                }

                handle.MarkFailed(TranscodeJobErrorCodes.Cancelled);
            }
            catch (Exception exception)
            {
                if (finalPath is not null)
                {
                    DeleteQuietly(finalPath);
                }

                _logger.LogError(
                    "The VOD transcode job for item {VodId} failed ({ErrorType}).",
                    vodId,
                    exception.GetType().Name);
                handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
            }
            finally
            {
                DeleteDirectoryQuietly(runDirectory);
            }
        }

        /// <summary>Executes one episode transcode job.</summary>
        public async Task ExecuteEpisodeAsync(
            Guid seriesId,
            Guid episodeId,
            VodTranscodeFormat format,
            TranscodeJobHandle handle,
            CancellationToken cancellationToken)
        {
            var runId = Guid.NewGuid();
            var runDirectory = _output.TranscodeRunDirectory(runId);
            string? finalPath = null;

            try
            {
                Directory.CreateDirectory(runDirectory);

                Core.Series.Models.Episode? episode;
                Guid? expectedProfileId;

                await using (var scope = _scopes.CreateAsyncScope())
                {
                    var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                    var series = scope.ServiceProvider.GetRequiredService<ISeriesRepository>();
                    episode = await episodes.GetAsync(seriesId, episodeId, cancellationToken);
                    var parent = await series.GetAsync(seriesId, cancellationToken);

                    if (episode is null || parent is null)
                    {
                        handle.MarkFailed(TranscodeJobErrorCodes.SourceChanged);
                        return;
                    }

                    expectedProfileId = parent.TranscodingProfileId;
                }

                var expectedSource = episode.Source;
                TranscodingProfile? profile = null;

                if (expectedProfileId is { } profileId)
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var profiles = scope.ServiceProvider.GetRequiredService<ITranscodingProfileRepository>();
                    profile = await profiles.GetAsync(profileId, cancellationToken);

                    if (profile is null)
                    {
                        handle.MarkFailed(TranscodeJobErrorCodes.SourceChanged);
                        return;
                    }
                }

                var acquired = await _acquirer.AcquireAsync(expectedSource, runDirectory, cancellationToken);

                if (!acquired.Succeeded || acquired.InputPath is null)
                {
                    handle.MarkFailed(acquired.FailureCode ?? TranscodeJobErrorCodes.SourceUnavailable);
                    return;
                }

                var extension = FfmpegArgumentBuilder.ExtensionOf(format);
                var tempOutput = Path.Combine(runDirectory, $"output.{extension}");
                var completed = await RunFfmpegAsync(
                    profile,
                    acquired.InputPath,
                    tempOutput,
                    format,
                    runDirectory,
                    handle,
                    cancellationToken);

                if (!completed)
                {
                    return;
                }

                finalPath = _output.TranscodeOutputPath(isEpisode: true, episodeId, runId, extension);
                Directory.CreateDirectory(Path.GetDirectoryName(finalPath)!);

                try
                {
                    File.Move(tempOutput, finalPath, overwrite: true);
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                {
                    _logger.LogWarning(
                        "Moving the episode transcode output for episode {EpisodeId} failed ({ErrorType}).",
                        episodeId,
                        exception.GetType().Name);
                    handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                    return;
                }

                bool switched;

                try
                {
                    await using var scope = _scopes.CreateAsyncScope();
                    var episodes = scope.ServiceProvider.GetRequiredService<IEpisodeRepository>();
                    switched = await episodes.SwitchPlaybackIfUnchangedAsync(
                        seriesId,
                        episodeId,
                        expectedSource,
                        expectedProfileId,
                        finalPath,
                        CancellationToken.None);
                }
                catch (Exception exception)
                {
                    DeleteQuietly(finalPath);
                    _logger.LogWarning(
                        "Switching episode {EpisodeId} to its transcode output failed ({ErrorType}).",
                        episodeId,
                        exception.GetType().Name);
                    handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                    return;
                }

                if (!switched)
                {
                    DeleteQuietly(finalPath);
                    finalPath = null;
                    handle.MarkFailed(TranscodeJobErrorCodes.SourceChanged);
                    return;
                }

                if (_output.IsManagedTranscodeOutput(expectedSource, isEpisode: true, episodeId)
                    && !string.Equals(expectedSource, finalPath, StringComparison.OrdinalIgnoreCase))
                {
                    DeleteQuietly(expectedSource);
                }

                finalPath = null;
                handle.MarkSucceeded();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                if (finalPath is not null)
                {
                    DeleteQuietly(finalPath);
                }

                handle.MarkFailed(TranscodeJobErrorCodes.Cancelled);
            }
            catch (Exception exception)
            {
                if (finalPath is not null)
                {
                    DeleteQuietly(finalPath);
                }

                _logger.LogError(
                    "The episode transcode job for episode {EpisodeId} failed ({ErrorType}).",
                    episodeId,
                    exception.GetType().Name);
                handle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
            }
            finally
            {
                DeleteDirectoryQuietly(runDirectory);
            }
        }

        private async Task<bool> RunFfmpegAsync(
            TranscodingProfile? profile,
            string inputPath,
            string outputPath,
            VodTranscodeFormat format,
            string runDirectory,
            TranscodeJobHandle jobHandle,
            CancellationToken cancellationToken)
        {
            var availability = await _runner.CheckAsync(cancellationToken);

            if (!availability.Available)
            {
                jobHandle.MarkFailed(TranscodeJobErrorCodes.FfmpegUnavailable);
                return false;
            }

            var arguments = FfmpegArgumentBuilder.BuildTranscode(
                profile,
                inputPath,
                outputPath,
                format,
                _environment.ContentRootPath);
            var spec = new StreamProcessSpec
            {
                Arguments = arguments,
                WorkingDirectory = runDirectory,
                OutputMarker = runDirectory
            };

            IStreamProcessHandle process;

            try
            {
                process = await _runner.StartAsync(spec, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                jobHandle.MarkFailed(TranscodeJobErrorCodes.Cancelled);
                return false;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Starting the transcode ffmpeg process failed ({ErrorType}).",
                    exception.GetType().Name);
                jobHandle.MarkFailed(TranscodeJobErrorCodes.FfmpegUnavailable);
                return false;
            }

            try
            {
                var exitCode = await process.ExitTask.WaitAsync(cancellationToken);

                if (exitCode != 0
                    || !File.Exists(outputPath)
                    || new FileInfo(outputPath).Length == 0)
                {
                    jobHandle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                    return false;
                }

                return true;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await process.TerminateAsync(
                        TimeSpan.FromSeconds(Math.Max(0, _options.StopGraceSeconds)),
                        CancellationToken.None);
                }
                catch (Exception exception)
                {
                    _logger.LogWarning(
                        "Terminating the cancelled transcode process failed ({ErrorType}).",
                        exception.GetType().Name);
                }

                jobHandle.MarkFailed(TranscodeJobErrorCodes.Cancelled);
                return false;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "Waiting for the transcode ffmpeg process failed ({ErrorType}).",
                    exception.GetType().Name);
                jobHandle.MarkFailed(TranscodeJobErrorCodes.TranscodeFailed);
                return false;
            }
        }

        private static void DeleteQuietly(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
            }
        }

        private static void DeleteDirectoryQuietly(string directory)
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }
        }
    }
}
