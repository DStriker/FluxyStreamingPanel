using Fluxy.Core.Content.Interfaces;
using Fluxy.Core.Content.ReadModels;
using Fluxy.Core.Content.Repositories;

namespace Fluxy.Application.Content.Services
{
    /// <summary>
    /// Reads the bouquets package list for the client catalogue, counting only active content.
    /// </summary>
    public sealed class ClientBouquetService : IClientBouquetService
    {
        private readonly IBouquetRepository _bouquets;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientBouquetService"/> class.
        /// </summary>
        /// <param name="bouquets">Repository holding the bouquet and membership rows.</param>
        public ClientBouquetService(IBouquetRepository bouquets)
        {
            _bouquets = bouquets;
        }

        /// <inheritdoc />
        public Task<IReadOnlyList<ClientBouquetItem>> GetAllAsync(
            CancellationToken cancellationToken = default)
            => _bouquets.GetActiveAllAsync(cancellationToken);
    }
}
