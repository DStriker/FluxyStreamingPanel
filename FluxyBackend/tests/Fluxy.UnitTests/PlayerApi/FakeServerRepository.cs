using Fluxy.Core.Servers.Commands;
using Fluxy.Core.Servers.Enums;
using Fluxy.Core.Servers.Models;
using Fluxy.Core.Servers.ReadModels;
using Fluxy.Core.Servers.Repositories;

namespace Fluxy.UnitTests.PlayerApi
{
    /// <summary>Server repository fake exposing the single main row read.</summary>
    internal sealed class FakeServerRepository : IServerRepository
    {
        public Server? Server { get; set; }

        public Task<Server?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => Task.FromResult(Server);

        public Task<ServerPage> GetPageAsync(
            int page,
            int pageSize,
            string? search,
            ServerSortField sortBy,
            ServerSortOrder sortOrder,
            CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<ServerReference?> GetReferenceAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<ServerOption>> GetOptionsAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<IReadOnlyList<Server>> GetAllAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<int> CountReferencesAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> ExistsMainAsync(CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> IsNameTakenAsync(string name, Guid? exceptServer, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<Guid> AddAsync(ServerWrite server, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> UpdateAsync(Guid id, ServerWrite server, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();

        public Task<bool> RemoveAsync(Guid id, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }
}
