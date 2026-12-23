using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Interfaces;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Series.Repositories;

namespace Fluxy.Application.Series.Services
{
    /// <summary>
    /// Reads one series' episodes for the reseller content surface.
    /// </summary>
    /// <remarks>
    /// The service delegates to the repository's source-free path; the repository owns the SQL
    /// shape and the projections, as every other read in this layer does.
    /// </remarks>
    public sealed class ResellerEpisodeService : IResellerEpisodeService
    {
        private readonly IEpisodeRepository _episodes;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerEpisodeService"/> class.
        /// </summary>
        /// <param name="episodes">Repository holding the episode rows.</param>
        public ResellerEpisodeService(IEpisodeRepository episodes)
        {
            _episodes = episodes;
        }

        /// <inheritdoc />
        public Task<ResellerEpisodePage> GetPageAsync(
            Guid seriesId,
            int page,
            int pageSize,
            string? search,
            int? seasonNumber,
            EpisodeStatus? status,
            EpisodeType? type,
            EpisodeSortField sortBy,
            EpisodeSortOrder sortOrder,
            CancellationToken cancellationToken = default)
            => _episodes.GetResellerPageAsync(
                seriesId,
                page,
                pageSize,
                search,
                seasonNumber,
                status,
                type,
                sortBy,
                sortOrder,
                cancellationToken);
    }
}
