using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.ReadModels;

namespace Fluxy.Core.Subscriptions.Interfaces
{
    /// <summary>
    /// Reads the tariff plans available to a client's current account group.
    /// </summary>
    public interface IClientTariffPlanService
    {
        /// <summary>
        /// Reads one filtered page of the plans available to the caller's group.
        /// </summary>
        /// <param name="subject">Account whose current group scopes the read.</param>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many plans one page holds.</param>
        /// <param name="search">Case-insensitive substring of the name, or null.</param>
        /// <param name="sortBy">Column to order by.</param>
        /// <param name="sortOrder">Which way to run.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<TariffPlanPage> GetPageAsync(
            Guid subject,
            int page,
            int pageSize,
            string? search,
            TariffPlanSortField sortBy,
            TariffPlanSortOrder sortOrder,
            CancellationToken cancellationToken = default);
    }
}
