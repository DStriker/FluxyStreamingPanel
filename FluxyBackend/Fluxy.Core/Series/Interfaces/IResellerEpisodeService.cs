using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.ReadModels;

namespace Fluxy.Core.Series.Interfaces
{
    /// <summary>
    /// Reads the episodes of one series for the reseller content surface.
    /// </summary>
    /// <remarks>
    /// A dedicated read contract rather than the admin episode service: the reseller must never
    /// receive a source or an image address, and the search matches the display name only so a
    /// caller cannot probe for hidden playback paths.
    /// </remarks>
    public interface IResellerEpisodeService
    {
        /// <summary>Reads one filtered page of one series' episodes for a reseller.</summary>
        Task<ResellerEpisodePage> GetPageAsync(
            Guid seriesId,
            int page,
            int pageSize,
            string? search,
            int? seasonNumber,
            EpisodeStatus? status,
            EpisodeType? type,
            EpisodeSortField sortBy,
            EpisodeSortOrder sortOrder,
            CancellationToken cancellationToken = default);
    }
}
