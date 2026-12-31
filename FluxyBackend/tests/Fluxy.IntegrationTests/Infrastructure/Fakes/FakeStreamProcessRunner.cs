using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Outcomes;

namespace Fluxy.IntegrationTests.Infrastructure.Fakes
{
    /// <summary>
    /// In-memory replacement of the local ffmpeg runner for real-pipeline integration tests.
    /// Defaults to FFmpeg unavailable so P3a transcode refusal tests keep their contract; tests
    /// opt into availability and drive handles/artifacts explicitly.
    /// </summary>
    public sealed class FakeStreamProcessRunner : IStreamProcessRunner
    {
        private readonly object _sync = new();
        private int _nextPid = 42000;

        public FfmpegAvailability Availability { get; set; } = FfmpegAvailability.Missing();

        public int CheckCalls { get; private set; }

        public List<StreamProcessSpec> Started { get; } = [];

        public List<(int Pid, string Marker)> Inspected { get; } = [];

        public List<(int Pid, string Marker)> TerminateCalls { get; } = [];

        public List<(int Pid, string Marker)> TerminatedVerified { get; } = [];

        public Dictionary<int, ManagedProcessInspection> Inspections { get; } = [];

        /// <summary>Optional post-terminate inspection override keyed by PID (unconfirmed termination tests).</summary>
        public Dictionary<int, ManagedProcessInspection> PostTerminateInspections { get; } = [];

        public Func<StreamProcessSpec, Exception?>? StartFailure { get; set; }

        public Func<int, string, Exception?>? InspectFailure { get; set; }

        public Func<int, string, Exception?>? TerminateFailure { get; set; }

        public Action<StreamProcessSpec, FakeStreamProcessHandle>? OnStarted { get; set; }

        public List<FakeStreamProcessHandle> Handles { get; } = [];

        public Task<FfmpegAvailability> CheckAsync(CancellationToken cancellationToken = default)
        {
            CheckCalls++;
            return Task.FromResult(Availability);
        }

        public Task<IStreamProcessHandle> StartAsync(
            StreamProcessSpec spec,
            CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                var failure = StartFailure?.Invoke(spec);

                if (failure is not null)
                {
                    throw failure;
                }

                var pid = Interlocked.Increment(ref _nextPid);
                var handle = new FakeStreamProcessHandle(pid);
                Started.Add(spec);
                Handles.Add(handle);
                OnStarted?.Invoke(spec, handle);
                return Task.FromResult<IStreamProcessHandle>(handle);
            }
        }

        public Task<ManagedProcessInspection> InspectAsync(
            int pid,
            string outputMarker,
            CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                Inspected.Add((pid, outputMarker));

                if (InspectFailure?.Invoke(pid, outputMarker) is { } failure)
                {
                    throw failure;
                }

                if (Inspections.TryGetValue(pid, out var inspection))
                {
                    return Task.FromResult(inspection);
                }

                return Task.FromResult(
                    Handles.Any(handle => handle.Pid == pid && !handle.HasExited)
                        ? ManagedProcessInspection.Verified(pid)
                        : ManagedProcessInspection.Missing(pid));
            }
        }

        public Task TerminateAsync(
            int pid,
            string outputMarker,
            CancellationToken cancellationToken = default)
        {
            lock (_sync)
            {
                TerminateCalls.Add((pid, outputMarker));

                if (TerminateFailure?.Invoke(pid, outputMarker) is { } failure)
                {
                    throw failure;
                }

                var inspection = Inspections.TryGetValue(pid, out var configured)
                    ? configured
                    : Handles.Any(handle => handle.Pid == pid && !handle.HasExited)
                        ? ManagedProcessInspection.Verified(pid)
                        : ManagedProcessInspection.Missing(pid);

                if (inspection.State is ManagedProcessState.Verified)
                {
                    TerminatedVerified.Add((pid, outputMarker));
                    Inspections[pid] = PostTerminateInspections.TryGetValue(pid, out var postTerminate)
                        ? postTerminate
                        : ManagedProcessInspection.Missing(pid);

                    var handle = Handles.FirstOrDefault(candidate => candidate.Pid == pid);

                    if (handle is not null && !handle.HasExited)
                    {
                        handle.TerminateAsync(TimeSpan.Zero, cancellationToken).GetAwaiter().GetResult();
                    }
                }
            }

            return Task.CompletedTask;
        }

        public void Reset()
        {
            lock (_sync)
            {
                Availability = FfmpegAvailability.Missing();
                CheckCalls = 0;
                Started.Clear();
                Inspected.Clear();
                TerminateCalls.Clear();
                TerminatedVerified.Clear();
                Inspections.Clear();
                PostTerminateInspections.Clear();
                StartFailure = null;
                InspectFailure = null;
                TerminateFailure = null;
                OnStarted = null;
                Handles.Clear();
            }
        }
    }

    public sealed class FakeStreamProcessHandle : IStreamProcessHandle
    {
        private readonly TaskCompletionSource<int> _exit =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public FakeStreamProcessHandle(int pid)
        {
            Pid = pid;
        }

        public int Pid { get; }

        public Task<int> ExitTask => _exit.Task;

        public bool HasExited => _exit.Task.IsCompleted;

        public bool Terminated { get; private set; }

        public bool CompletesOnTerminate { get; set; } = true;

        public void SignalExit(int exitCode = 1)
            => _exit.TrySetResult(exitCode);

        public Task TerminateAsync(TimeSpan grace, CancellationToken cancellationToken = default)
        {
            Terminated = true;

            if (CompletesOnTerminate)
            {
                _exit.TrySetResult(137);
            }

            return Task.CompletedTask;
        }
    }
}
