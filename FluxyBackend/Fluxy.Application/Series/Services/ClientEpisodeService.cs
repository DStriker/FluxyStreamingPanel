using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.Interfaces;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Series.Repositories;

namespace Fluxy.Application.Series.Services
{
    /// <summary>
    /// Reads the active episodes of one series for the client surface.
    /// </summary>
    public sealed class ClientEpisodeService : IClientEpisodeService
    {
        private readonly IEpisodeRepository _episodes;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientEpisodeService"/> class.
        /// </summary>
        /// <param name="episodes">Repository holding the episode rows.</param>
        public ClientEpisodeService(IEpisodeRepository episodes)
        {
            _episodes = episodes;
        }

        /// <inheritdoc />
        public Task<ClientEpisodePage> GetPageAsync(
            Guid seriesId,
            int page,
            int pageSize,
            string? search,
            EpisodeSortField sortBy,
            EpisodeSortOrder sortOrder,
            CancellationToken cancellationToken = default)
            => _episodes.GetClientPageAsync(
                seriesId,
                page,
                pageSize,
                search,
                sortBy,
                sortOrder,
                cancellationToken);
    }
}
