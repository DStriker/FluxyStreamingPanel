using Fluxy.Core.Series.ReadModels;

namespace Fluxy.Core.Series.Interfaces
{
    /// <summary>
    /// Reads an active series from the global catalogue for the client surface.
    /// </summary>
    public interface IClientSeriesService
    {
        /// <summary>
        /// Reads one series only while it is active.
        /// </summary>
        /// <param name="id">Identifier of the series.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The safe client view for an active series, or null for a missing row and for an
        /// inactive one alike.
        /// </returns>
        Task<ClientSeriesItem?> GetActiveAsync(
            Guid id,
            CancellationToken cancellationToken = default);
    }
}
