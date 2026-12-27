using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Interfaces;
using Fluxy.Core.Epg.Outcomes;

namespace Fluxy.IntegrationTests.Infrastructure.Fakes
{
    /// <summary>
    /// The guide source fetcher the integration hosts replace the HTTP implementation with:
    /// every source answers declared bytes or a declared failure and no request leaves the
    /// process.
    /// </summary>
    /// <remarks>
    /// The production fetcher's SSRF guard refuses loopback and private targets by design, so a
    /// suite that wants to exercise a successful ingest cannot point at a local HTTP server. The
    /// seam is the Core contract, and this fake is what every integration test observes.
    /// </remarks>
    public sealed class FakeEpgSourceFetcher : IEpgSourceFetcher
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, EpgSourceFetchOutcome> _outcomes = new(StringComparer.Ordinal);
        private readonly List<string> _calls = [];
        private EpgSourceFetchOutcome _default = FailedWith(EpgRefreshFailure.HttpFailure);
        private Func<string, CancellationToken, Task>? _beforeAnswer;

        /// <summary>Addresses requested since the last reset, in call order.</summary>
        public IReadOnlyList<string> Calls
        {
            get
            {
                lock (_gate)
                {
                    return _calls.ToList();
                }
            }
        }

        /// <summary>Declares the answer one specific source URL receives.</summary>
        public void SetOutcome(string sourceUrl, EpgSourceFetchOutcome outcome)
        {
            lock (_gate)
            {
                _outcomes[sourceUrl] = outcome;
            }
        }

        /// <summary>Declares the answer a source URL without its own outcome receives.</summary>
        public void SetDefault(EpgSourceFetchOutcome outcome)
        {
            lock (_gate)
            {
                _default = outcome;
            }
        }

        /// <summary>
        /// Test-only hook awaited after a call is recorded and before the declared outcome is
        /// returned. A concurrency test uses it to hold one sweep inside the fetcher while a
        /// second request arrives; the default is no hook.
        /// </summary>
        /// <param name="hook">The hook to await, or null to clear it.</param>
        public void SetBeforeAnswer(Func<string, CancellationToken, Task>? hook)
        {
            lock (_gate)
            {
                _beforeAnswer = hook;
            }
        }

        /// <summary>Clears every declaration, the hook and call, restoring the default failure.</summary>
        public void Reset()
        {
            lock (_gate)
            {
                _outcomes.Clear();
                _calls.Clear();
                _default = FailedWith(EpgRefreshFailure.HttpFailure);
                _beforeAnswer = null;
            }
        }

        /// <inheritdoc />
        public async Task<EpgSourceFetchOutcome> FetchAsync(
            string sourceUrl,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            Func<string, CancellationToken, Task>? hook;
            EpgSourceFetchOutcome outcome;

            lock (_gate)
            {
                _calls.Add(sourceUrl);
                hook = _beforeAnswer;
                outcome = _outcomes.TryGetValue(sourceUrl, out var declared)
                    ? declared
                    : _default;
            }

            if (hook is not null)
            {
                await hook(sourceUrl, cancellationToken);
            }

            return outcome;
        }

        /// <summary>A successful answer carrying decoded XML text.</summary>
        public static EpgSourceFetchOutcome SucceededWith(string xml)
            => new() { Succeeded = true, Xml = xml };

        /// <summary>A failure answer carrying one category.</summary>
        public static EpgSourceFetchOutcome FailedWith(EpgRefreshFailure failure)
            => new() { Succeeded = false, Failure = failure };
    }
}
