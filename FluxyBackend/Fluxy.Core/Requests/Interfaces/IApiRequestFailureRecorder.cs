using Fluxy.Core.Requests.Commands;

namespace Fluxy.Core.Requests.Interfaces
{
    /// <summary>
    /// Best-effort capture path for refused public-API requests.
    /// </summary>
    /// <remarks>
    /// A journal write failure must never turn an intended neutral 404 into a 500. The
    /// implementation logs and meters the failure and returns; it never throws for a refused
    /// request.
    /// </remarks>
    public interface IApiRequestFailureRecorder
    {
        /// <summary>
        /// Resolves the network snapshot and inserts one failure row.
        /// </summary>
        /// <param name="failure">The refusal facts captured by the guard.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task RecordAsync(
            RecordApiRequestFailure failure,
            CancellationToken cancellationToken = default);
    }
}
