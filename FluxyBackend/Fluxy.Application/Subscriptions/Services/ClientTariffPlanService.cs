using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Users.Repositories;

namespace Fluxy.Application.Subscriptions.Services
{
    /// <summary>
    /// Reads the tariff plans available to a client's current account group.
    /// </summary>
    /// <remarks>
    /// The group is resolved from the account row on every call, never from the query string or
    /// the token, so a move to another group changes the answer immediately. The read reuses the
    /// plan page's <c>availableToGroupId</c> predicate, applied before the count.
    /// </remarks>
    public sealed class ClientTariffPlanService : IClientTariffPlanService
    {
        private readonly ITariffPlanService _plans;
        private readonly IUserRepository _users;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientTariffPlanService"/> class.
        /// </summary>
        /// <param name="plans">Service that reads the plan pages.</param>
        /// <param name="users">Repository that resolves the caller's current group.</param>
        public ClientTariffPlanService(
            ITariffPlanService plans,
            IUserRepository users)
        {
            _plans = plans;
            _users = users;
        }

        /// <inheritdoc />
        public async Task<TariffPlanPage> GetPageAsync(
            Guid subject,
            int page,
            int pageSize,
            string? search,
            TariffPlanSortField sortBy,
            TariffPlanSortOrder sortOrder,
            CancellationToken cancellationToken = default)
        {
            var account = await _users.FindByIdAsync(subject, cancellationToken);

            if (account is null)
            {
                return new TariffPlanPage
                {
                    Items = [],
                    Total = 0,
                    Page = page,
                    PageSize = pageSize
                };
            }

            return await _plans.GetPageAsync(
                page,
                pageSize,
                search,
                sortBy,
                sortOrder,
                cancellationToken,
                availableToGroupId: account.GroupId);
        }
    }
}
