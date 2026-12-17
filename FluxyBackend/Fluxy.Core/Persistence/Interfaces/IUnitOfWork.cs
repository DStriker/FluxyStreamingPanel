using Fluxy.Core.Persistence.Exceptions;

namespace Fluxy.Core.Persistence.Interfaces
{
    /// <summary>
    /// Commits everything the repositories of one request have staged.
    /// </summary>
    /// <remarks>
    /// The unit of work exists so that a business operation is one save rather than a save per
    /// repository call. A caller that stages an account and its rules, or a refresh token and
    /// its replacement, decides where the transaction boundary is; a repository that saved on
    /// its own would decide it instead, and the second half of the operation could fail after
    /// the first half had already been committed.
    ///
    /// Revokes and cleanups that use <c>ExecuteUpdate</c>/<c>ExecuteDelete</c> are exempt by
    /// design: they run immediately and cannot be rolled back by this method.
    /// </remarks>
    public interface IUnitOfWork
    {
        /// <summary>
        /// Writes every staged change as one transaction.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <exception cref="UniqueViolationException">
        /// A unique index refused the write. The exception names the index so the caller can
        /// decide whether the refusal is an outcome it understands.
        /// </exception>
        Task SaveChangesAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Runs <paramref name="work"/> inside one database transaction, committing when it
        /// returns and rolling back when it throws.
        /// </summary>
        /// <typeparam name="T">What the work answers.</typeparam>
        /// <param name="work">The operation to run inside the transaction.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Whatever <paramref name="work"/> answered, after the commit.</returns>
        /// <remarks>
        /// <para>
        /// <b>Why this exists.</b> <c>ExecuteUpdate</c>/<c>ExecuteDelete</c> are immediate and
        /// cannot be rolled back by <see cref="SaveChangesAsync"/>; a conditional decrement that
        /// spends credit must share one transaction with the row and the log it pays for, or a
        /// failed insert leaves the balance spent and the subscription unwritten. A business
        /// operation is therefore one transaction and one save inside it.
        /// </para>
        /// <para>
        /// The Application layer calls this without ever naming an EF type: the transaction is a
        /// persistence mechanism of this layer, and the work is ordinary domain code.
        /// </para>
        /// <para>
        /// A transaction already open on the context is not nested - the work joins it, and the
        /// outermost call owns the commit. That keeps a caller from having to know whether it is
        /// the first to open one.
        /// </para>
        /// </remarks>
        Task<T> ExecuteInTransactionAsync<T>(
            Func<CancellationToken, Task<T>> work,
            CancellationToken cancellationToken = default);
    }
}
