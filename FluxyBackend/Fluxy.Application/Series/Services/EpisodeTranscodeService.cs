using Fluxy.Core.Series.Interfaces;
using Fluxy.Core.Series.Outcomes;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Vod.Enums;

namespace Fluxy.Application.Series.Services
{
    /// <summary>
    /// The episode transcoding surface: probes FFmpeg 9.1 availability, exposes the latest job
    /// snapshot and starts real asynchronous jobs through the shared coordinator/executor.
    /// </summary>
    public sealed class EpisodeTranscodeService : IEpisodeTranscodeService
    {
        private static readonly IReadOnlyList<VodTranscodeFormat> Formats =
        [
            VodTranscodeFormat.Mp4,
            VodTranscodeFormat.Avi,
            VodTranscodeFormat.Mkv,
            VodTranscodeFormat.Mpg,
            VodTranscodeFormat.Flv
        ];

        private static readonly string[] FormatRule =
            ["The format must be one of: mp4, avi, mkv, mpg, flv."];

        private readonly IStreamProcessRunner _runner;
        private readonly Streaming.Services.TranscodeJobCoordinator _coordinator;
        private readonly Streaming.Services.TranscodeJobExecutor _executor;

        /// <summary>
        /// Initializes a new instance of the <see cref="EpisodeTranscodeService"/> class.
        /// </summary>
        public EpisodeTranscodeService(
            IStreamProcessRunner runner,
            Streaming.Services.TranscodeJobCoordinator coordinator,
            Streaming.Services.TranscodeJobExecutor executor)
        {
            _runner = runner;
            _coordinator = coordinator;
            _executor = executor;
        }

        /// <inheritdoc />
        public async Task<EpisodeTranscodeAvailability> GetAvailabilityAsync(
            Guid? episodeId,
            CancellationToken cancellationToken = default)
        {
            var availability = await _runner.CheckAsync(cancellationToken);

            return new EpisodeTranscodeAvailability
            {
                Available = availability.Available,
                Formats = Formats,
                Job = episodeId is { } id ? _coordinator.GetEpisodeJob(id) : null
            };
        }

        /// <inheritdoc />
        public async Task<EpisodeTranscodeOutcome> RequestAsync(
            Guid seriesId,
            Guid episodeId,
            VodTranscodeFormat format,
            CancellationToken cancellationToken = default)
        {
            if (!Enum.IsDefined(format))
            {
                return new EpisodeTranscodeOutcome
                {
                    Action = VodTranscodeAction.Invalid,
                    Format = format,
                    Errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        ["Format"] = FormatRule
                    }
                };
            }

            var availability = await _runner.CheckAsync(cancellationToken);

            if (!availability.Available)
            {
                return new EpisodeTranscodeOutcome
                {
                    Action = VodTranscodeAction.Unavailable,
                    Format = format
                };
            }

            var handle = _coordinator.TryStartEpisode(episodeId, format);

            if (handle is null)
            {
                return new EpisodeTranscodeOutcome
                {
                    Action = VodTranscodeAction.InProgress,
                    Format = format
                };
            }

            _coordinator.Run(
                handle,
                token => _executor.ExecuteEpisodeAsync(seriesId, episodeId, format, handle, token));

            return new EpisodeTranscodeOutcome
            {
                Action = VodTranscodeAction.Started,
                Format = format
            };
        }
    }
}
