using Fluxy.Core.Series.Enums;
using Fluxy.Core.Series.ReadModels;

namespace Fluxy.Core.Series.Interfaces
{
    /// <summary>
    /// Reads the active episodes of one series for the client surface.
    /// </summary>
    /// <remarks>
    /// A dedicated contract rather than the admin episode read: the client search matches the
    /// display name only and the projection carries no source, image address or state flag.
    /// </remarks>
    public interface IClientEpisodeService
    {
        /// <summary>Reads one filtered page of active episodes of one series.</summary>
        /// <param name="seriesId">Series the episodes belong to.</param>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many episodes one page holds.</param>
        /// <param name="search">Case-insensitive substring of the display name, or null.</param>
        /// <param name="sortBy">Column to order by.</param>
        /// <param name="sortOrder">Which way to run.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<ClientEpisodePage> GetPageAsync(
            Guid seriesId,
            int page,
            int pageSize,
            string? search,
            EpisodeSortField sortBy,
            EpisodeSortOrder sortOrder,
            CancellationToken cancellationToken = default);
    }
}
