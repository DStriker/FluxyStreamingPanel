using Fluxy.Core.Archive.Models;
using Fluxy.Core.Streaming.Outcomes;

namespace Fluxy.Core.Archive.Interfaces
{
    /// <summary>
    /// Public timeshift archive reading: validation, coverage, chunk selection, Range mapping
    /// and the one active connection row per valid response.
    /// </summary>
    public interface ITimeshiftService
    {
        /// <summary>
        /// Validates one timeshift request and answers a neutral refusal, a 416 range answer or
        /// a ready stream session.
        /// </summary>
        /// <param name="request">Request facts resolved by the guard.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<RelayOutcome> OpenAsync(
            TimeshiftRequest request,
            CancellationToken cancellationToken = default);
    }
}
