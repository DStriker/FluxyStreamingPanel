using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Interfaces;
using Fluxy.Core.Vod.Outcomes;
using Fluxy.Core.Vod.ReadModels;

namespace Fluxy.Application.Vod.Services
{
    /// <summary>
    /// The VOD transcoding surface: probes FFmpeg 9.1 availability, exposes the latest job
    /// snapshot and starts real asynchronous jobs through the job coordinator/executor.
    /// </summary>
    public sealed class VodTranscodeService : IVodTranscodeService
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
        /// Initializes a new instance of the <see cref="VodTranscodeService"/> class.
        /// </summary>
        public VodTranscodeService(
            IStreamProcessRunner runner,
            Streaming.Services.TranscodeJobCoordinator coordinator,
            Streaming.Services.TranscodeJobExecutor executor)
        {
            _runner = runner;
            _coordinator = coordinator;
            _executor = executor;
        }

        /// <inheritdoc />
        public async Task<VodTranscodeAvailability> GetAvailabilityAsync(
            Guid? vodId,
            CancellationToken cancellationToken = default)
        {
            var availability = await _runner.CheckAsync(cancellationToken);

            return new VodTranscodeAvailability
            {
                Available = availability.Available,
                Formats = Formats,
                Job = vodId is { } id ? _coordinator.GetVodJob(id) : null
            };
        }

        /// <inheritdoc />
        public async Task<VodTranscodeOutcome> RequestAsync(
            Guid vodId,
            VodTranscodeFormat format,
            CancellationToken cancellationToken = default)
        {
            if (!Enum.IsDefined(format))
            {
                return new VodTranscodeOutcome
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
                return new VodTranscodeOutcome
                {
                    Action = VodTranscodeAction.Unavailable,
                    Format = format
                };
            }

            var handle = _coordinator.TryStartVod(vodId, format);

            if (handle is null)
            {
                return new VodTranscodeOutcome
                {
                    Action = VodTranscodeAction.InProgress,
                    Format = format
                };
            }

            _coordinator.Run(
                handle,
                token => _executor.ExecuteVodAsync(vodId, format, handle, token));

            return new VodTranscodeOutcome
            {
                Action = VodTranscodeAction.Started,
                Format = format
            };
        }
    }
}
