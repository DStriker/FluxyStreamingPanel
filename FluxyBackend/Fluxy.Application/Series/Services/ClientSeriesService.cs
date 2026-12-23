using Fluxy.Core.Series.Interfaces;
using Fluxy.Core.Series.ReadModels;
using Fluxy.Core.Series.Repositories;

namespace Fluxy.Application.Series.Services
{
    /// <summary>
    /// Reads an active series from the global catalogue for the client surface.
    /// </summary>
    public sealed class ClientSeriesService : IClientSeriesService
    {
        private readonly ISeriesRepository _series;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientSeriesService"/> class.
        /// </summary>
        /// <param name="series">Repository holding the series rows.</param>
        public ClientSeriesService(ISeriesRepository series)
        {
            _series = series;
        }

        /// <inheritdoc />
        public Task<ClientSeriesItem?> GetActiveAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => _series.GetActiveAsync(id, cancellationToken);
    }
}
