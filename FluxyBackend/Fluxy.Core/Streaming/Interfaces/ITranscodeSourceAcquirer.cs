using Fluxy.Core.Streaming.Outcomes;

namespace Fluxy.Core.Streaming.Interfaces
{
    /// <summary>
    /// Acquires the input of one transcode job: downloads an http/https source to temp or
    /// resolves an existing local file, without ever overwriting the original.
    /// </summary>
    public interface ITranscodeSourceAcquirer
    {
        /// <summary>
        /// Acquires one admin-configured source for a transcode run.
        /// </summary>
        /// <param name="source">Configured item/episode source.</param>
        /// <param name="tempDirectory">Per-run temp directory to download into.</param>
        /// <param name="cancellationToken">Token cancelled when the job is cancelled.</param>
        Task<TranscodeSourceAcquisition> AcquireAsync(
            string source,
            string tempDirectory,
            CancellationToken cancellationToken = default);
    }
}
