using Fluxy.Core.Content.ReadModels;

namespace Fluxy.Core.Content.Interfaces
{
    /// <summary>
    /// Reads the bouquets package list for the client catalogue.
    /// </summary>
    public interface IClientBouquetService
    {
        /// <summary>
        /// Reads every bouquet in the installation's own bouquet order, with active-only
        /// content counts.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<IReadOnlyList<ClientBouquetItem>> GetAllAsync(
            CancellationToken cancellationToken = default);
    }
}
