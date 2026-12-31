using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.Outcomes;
using Fluxy.Core.Vod.ReadModels;

namespace Fluxy.Core.Vod.Interfaces
{
    /// <summary>
    /// Answers whether the installation can transcode and starts real asynchronous VOD jobs.
    /// </summary>
    public interface IVodTranscodeService
    {
        /// <summary>
        /// Reports availability, the five formats and the latest job snapshot for an item.
        /// </summary>
        /// <param name="vodId">Item to read the latest job for, or null for installation-only availability.</param>
        /// <param name="cancellationToken">Token to cancel the probe.</param>
        Task<VodTranscodeAvailability> GetAvailabilityAsync(
            Guid? vodId,
            CancellationToken cancellationToken = default);

        /// <summary>Asks for one item to be converted to one format.</summary>
        /// <param name="vodId">Identifier of the item.</param>
        /// <param name="format">Container wanted.</param>
        /// <param name="cancellationToken">Token to cancel the request.</param>
        Task<VodTranscodeOutcome> RequestAsync(
            Guid vodId,
            VodTranscodeFormat format,
            CancellationToken cancellationToken = default);
    }
}
