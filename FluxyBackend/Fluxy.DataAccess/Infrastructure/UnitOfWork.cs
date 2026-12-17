using Fluxy.Core.Persistence.Exceptions;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.DataAccess.Context;

namespace Fluxy.DataAccess.Infrastructure
{
    /// <summary>
    /// Commits the staged changes of one request through the context that holds them.
    /// </summary>
    /// <remarks>
    /// The save goes through <c>SaveChangesCheckedAsync</c>, so a unique refusal reaches the
    /// caller as <see cref="UniqueViolationException"/> carrying the index name, and the change
    /// tracker is cleared before the exception leaves. A service that catches the refusal can
    /// therefore continue with a clean tracker instead of retrying the rows that were refused.
    /// </remarks>
    internal sealed class UnitOfWork : IUnitOfWork
    {
        private readonly FluxyDbContext _context;

        /// <summary>
        /// Initializes a new instance of the <see cref="UnitOfWork"/> class.
        /// </summary>
        /// <param name="context">Context whose staged changes are written.</param>
        public UnitOfWork(FluxyDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
            => _context.SaveChangesCheckedAsync(cancellationToken);

        /// <inheritdoc />
        public async Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> work,
            CancellationToken cancellationToken = default)
        {
            // A transaction already open is joined rather than nested: the outermost call owns the
            // commit, so a caller never has to know whether it is the first to open one. The
            // provider refuses a nested BeginTransaction on its own, and asking first keeps that
            // from surfacing as a provider error.
            if (_context.Database.CurrentTransaction is not null)
            {
                return await work(cancellationToken);
            }

            await using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);

            try
            {
                var result = await work(cancellationToken);

                await transaction.CommitAsync(cancellationToken);

                return result;
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);

                throw;
            }
        }
    }
}
