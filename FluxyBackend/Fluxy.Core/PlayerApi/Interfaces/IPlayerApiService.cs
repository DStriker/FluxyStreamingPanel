namespace Fluxy.Core.PlayerApi.Interfaces
{
    /// <summary>
    /// Builds every Player API answer as the plain JSON string the public endpoint serves.
    /// </summary>
    /// <remarks>
    /// The JSON shape is Application-owned, matching the public guide's non-enveloped wire
    /// precedent. A null return means content was not found (for base info it is defensive; the
    /// guard already refuses unknown playlist ids) and the controller answers the neutral 404 with
    /// the shared failure recorder. Lists and categories always answer a JSON page, even when
    /// empty.
    /// </remarks>
    public interface IPlayerApiService
    {
        /// <summary>Base info for a playlist id, or null when the id is unknown.</summary>
        Task<string?> GetBaseInfoJsonAsync(string playlistId, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible running video streams.</summary>
        Task<string> GetVideoStreamsJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible running video streams filtered by category id.</summary>
        Task<string> GetVideoStreamsByCategoryJsonAsync(string playlistId, string? categoryId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible video stream categories.</summary>
        Task<string> GetVideoCategoriesJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible running audio streams.</summary>
        Task<string> GetAudioStreamsJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible running audio streams filtered by category id.</summary>
        Task<string> GetAudioStreamsByCategoryJsonAsync(string playlistId, string? categoryId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible audio stream categories.</summary>
        Task<string> GetAudioCategoriesJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible active on-demand items.</summary>
        Task<string> GetVodsJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible active on-demand items filtered by category id.</summary>
        Task<string> GetVodsByCategoryJsonAsync(string playlistId, string? categoryId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible on-demand categories.</summary>
        Task<string> GetVodCategoriesJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>One visible active on-demand item's info, or null when unavailable.</summary>
        Task<string?> GetVodInfoJsonAsync(string playlistId, string? vodId, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible active series.</summary>
        Task<string> GetSeriesJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible active series filtered by category id.</summary>
        Task<string> GetSeriesByCategoryJsonAsync(string playlistId, string? categoryId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>Paginated visible series categories.</summary>
        Task<string> GetSeriesCategoriesJsonAsync(string playlistId, string? page, string? limit, CancellationToken cancellationToken = default);

        /// <summary>One visible active series' info with episodes, or null when unavailable.</summary>
        Task<string?> GetSeriesInfoJsonAsync(string playlistId, string? seriesId, CancellationToken cancellationToken = default);

        /// <summary>Full EPG array for a visible running video stream, or null when the stream is unavailable.</summary>
        Task<string?> GetEpgJsonAsync(string playlistId, string? videoStreamId, CancellationToken cancellationToken = default);

        /// <summary>Short EPG array for a visible running video stream, or null when the stream is unavailable.</summary>
        Task<string?> GetShortEpgJsonAsync(string playlistId, string? videoStreamId, CancellationToken cancellationToken = default);
    }
}
