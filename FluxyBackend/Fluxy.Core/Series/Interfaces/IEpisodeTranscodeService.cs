using Fluxy.Core.Series.Outcomes;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Vod.Enums;

namespace Fluxy.Core.Series.Interfaces
{
    /// <summary>
    /// Answers whether the installation can transcode episodes and starts real asynchronous jobs.
    /// </summary>
    public interface IEpisodeTranscodeService
    {
        /// <summary>
        /// Reports availability, the five formats and the latest job snapshot for an episode.
        /// </summary>
        /// <param name="episodeId">Episode to read the latest job for, or null for installation-only availability.</param>
        /// <param name="cancellationToken">Token to cancel the probe.</param>
        Task<EpisodeTranscodeAvailability> GetAvailabilityAsync(
            Guid? episodeId,
            CancellationToken cancellationToken = default);

        /// <summary>Asks for one episode to be converted to one format.</summary>
        Task<EpisodeTranscodeOutcome> RequestAsync(
            Guid seriesId,
            Guid episodeId,
            VodTranscodeFormat format,
            CancellationToken cancellationToken = default);
    }
}
