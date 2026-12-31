using Fluxy.Core.Vod.Enums;
using Fluxy.Core.Vod.ReadModels;
using Fluxy.Core.Vod.Utils;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// One running transcode job's cancellation token and completion methods.
    /// </summary>
    public sealed class TranscodeJobHandle
    {
        private readonly TranscodeJobCoordinator _coordinator;
        private readonly CancellationTokenSource _source;
        private int _completed;

        internal TranscodeJobHandle(
            TranscodeJobCoordinator coordinator,
            string key,
            VodTranscodeFormat format,
            DateTimeOffset startedAt,
            CancellationToken shutdownToken)
        {
            _coordinator = coordinator;
            Key = key;
            Format = format;
            StartedAt = startedAt;
            _source = CancellationTokenSource.CreateLinkedTokenSource(shutdownToken);
            Token = _source.Token;
        }

        /// <summary>Internal per-item key.</summary>
        public string Key { get; }

        /// <summary>Container the job was asked for.</summary>
        public VodTranscodeFormat Format { get; }

        /// <summary>When the job started.</summary>
        public DateTimeOffset StartedAt { get; }

        /// <summary>Token cancelled on shutdown.</summary>
        public CancellationToken Token { get; }

        /// <summary>Whether completion was already reported.</summary>
        public bool IsCompleted => Volatile.Read(ref _completed) == 1;

        /// <summary>Records a successful job.</summary>
        public void MarkSucceeded()
            => Complete(succeeded: true, errorCode: null);

        /// <summary>Records a failed job with one safe error code.</summary>
        /// <param name="errorCode">One of <see cref="TranscodeJobErrorCodes"/>.</param>
        public void MarkFailed(string errorCode)
            => Complete(succeeded: false, errorCode: errorCode);

        /// <summary>Cancels the job's token (shutdown).</summary>
        internal void Cancel()
        {
            try
            {
                _source.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        private void Complete(bool succeeded, string? errorCode)
        {
            if (Interlocked.Exchange(ref _completed, 1) == 1)
            {
                return;
            }

            _coordinator.Complete(this, succeeded, errorCode);

            try
            {
                _source.Dispose();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }
}
