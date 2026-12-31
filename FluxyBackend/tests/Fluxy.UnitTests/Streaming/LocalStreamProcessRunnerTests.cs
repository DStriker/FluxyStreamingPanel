using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Fluxy.Application.Streaming.Services;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.Streaming
{
    public sealed class LocalStreamProcessRunnerTests
    {
        private static LocalStreamProcessRunner Runner(string ffmpegPath)
        {
            var options = new StreamingOptions
            {
                FfmpegPath = ffmpegPath,
                FfmpegProbeTimeoutSeconds = 5,
                StopGraceSeconds = 1
            };
            return new LocalStreamProcessRunner(
                options,
                new FakeTimeProvider(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero)),
                NullLogger<LocalStreamProcessRunner>.Instance);
        }

        [Fact]
        public async Task MissingConfiguredBinaryReportsMissingWithoutThrowing()
        {
            var runner = Runner("fluxy-no-such-ffmpeg-" + Guid.NewGuid().ToString("N"));

            var availability = await runner.CheckAsync(TestContext.Current.CancellationToken);

            Assert.False(availability.Available);
            Assert.Equal(FfmpegAvailabilityReason.Missing, availability.Reason);
        }

        [Fact]
        public async Task StartFailsClearlyWhenConfiguredExecutableIsAbsent()
        {
            var runner = Runner("fluxy-no-such-ffmpeg-" + Guid.NewGuid().ToString("N"));
            var working = Path.GetTempPath();
            var spec = new StreamProcessSpec
            {
                Arguments = ["-hide_banner", "-version"],
                WorkingDirectory = working,
                OutputMarker = working
            };

            await Assert.ThrowsAnyAsync<Exception>(
                () => runner.StartAsync(spec, TestContext.Current.CancellationToken));
        }

        [Fact]
        public async Task UnverifiedOrMissingPidsAreNeverKilled()
        {
            var runner = Runner("ffmpeg");
            var marker = Path.Combine(Path.GetTempPath(), "fluxy-marker-" + Guid.NewGuid().ToString("N"));
            var self = Environment.ProcessId;

            var inspection = await runner.InspectAsync(self, marker, TestContext.Current.CancellationToken);
            Assert.NotEqual(ManagedProcessState.Verified, inspection.State);

            await runner.TerminateAsync(self, marker, TestContext.Current.CancellationToken);

            using var process = Process.GetProcessById(self);
            Assert.False(process.HasExited);

            var missing = await runner.InspectAsync(int.MaxValue - 1, marker, TestContext.Current.CancellationToken);
            Assert.Equal(ManagedProcessState.Missing, missing.State);
        }

        private static async Task<ManagedProcessInspection> WaitForVerifiedAsync(
            LocalStreamProcessRunner runner,
            int pid,
            string marker,
            CancellationToken cancellationToken)
        {
            var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
            ManagedProcessInspection inspection;

            do
            {
                inspection = await runner.InspectAsync(pid, marker, cancellationToken);

                if (inspection.State is ManagedProcessState.Verified)
                {
                    return inspection;
                }

                await Task.Delay(50, cancellationToken);
            }
            while (DateTimeOffset.UtcNow < deadline);

            return inspection;
        }

        [Fact]
        public async Task RootedSymlinkConfiguredPathIsCanonicalizedAndVerified()
        {
            var target = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("ComSpec")
                : File.Exists("/bin/sh") ? "/bin/sh" : null;

            if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
            {
                Assert.Skip("No shell executable is available for the symlink child test.");
            }

            var directory = Path.Combine(Path.GetTempPath(), "fluxy-link-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var link = Path.Combine(directory, OperatingSystem.IsWindows() ? "ffmpeg-link.exe" : "ffmpeg-link");
            IStreamProcessHandle? handle = null;

            try
            {
                try
                {
                    File.CreateSymbolicLink(link, target);
                }
                catch (Exception exception) when (exception is IOException
                    or UnauthorizedAccessException
                    or PlatformNotSupportedException
                    or NotSupportedException)
                {
                    Assert.Skip("Symbolic link creation is not permitted on this host.");
                }

                var marker = "fluxy-link-marker-" + Guid.NewGuid().ToString("N");
                var runner = Runner(link);
                var arguments = OperatingSystem.IsWindows()
                    ? new[] { "/c", $"ping -n 30 127.0.0.1 >nul & rem {marker}" }
                    : new[] { "-c", $"sleep 30; echo {marker}" };
                var started = await runner.StartAsync(
                    new StreamProcessSpec
                    {
                        Arguments = arguments,
                        WorkingDirectory = directory,
                        OutputMarker = marker
                    },
                    TestContext.Current.CancellationToken);
                handle = started;
                Assert.False(started.HasExited);

                var inspection = await WaitForVerifiedAsync(
                    runner,
                    started.Pid,
                    marker,
                    TestContext.Current.CancellationToken);
                Assert.Equal(ManagedProcessState.Verified, inspection.State);
                Assert.False(started.HasExited);

                await runner.TerminateAsync(started.Pid, marker, TestContext.Current.CancellationToken);
                await started.ExitTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
            finally
            {
                if (handle is { HasExited: false })
                {
                    await handle.TerminateAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                }

                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        [Fact]
        public async Task RootedIntermediateDirectorySymlinkConfiguredPathIsCanonicalizedAndVerified()
        {
            var target = OperatingSystem.IsWindows()
                ? Environment.GetEnvironmentVariable("ComSpec")
                : File.Exists("/bin/sh") ? "/bin/sh" : null;

            if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
            {
                Assert.Skip("No shell executable is available for the intermediate-symlink child test.");
            }

            var root = Path.Combine(Path.GetTempPath(), "fluxy-dirlink-" + Guid.NewGuid().ToString("N"));
            var realDirectory = Path.Combine(root, "real-bin");
            var linkDirectory = Path.Combine(root, "linked-bin");
            Directory.CreateDirectory(realDirectory);
            IStreamProcessHandle? handle = null;

            try
            {
                string executable;

                if (OperatingSystem.IsWindows())
                {
                    executable = Path.Combine(realDirectory, "ffmpeg-managed-copy.exe");
                    File.Copy(target, executable);
                }
                else
                {
                    executable = Path.Combine(realDirectory, "ffmpeg-sh");
                    File.CreateSymbolicLink(executable, target);
                }

                try
                {
                    Directory.CreateSymbolicLink(linkDirectory, realDirectory);
                }
                catch (Exception exception) when (exception is IOException
                    or UnauthorizedAccessException
                    or PlatformNotSupportedException
                    or NotSupportedException)
                {
                    Assert.Skip("Directory symbolic link creation is not permitted on this host.");
                }

                var configured = Path.Combine(
                    linkDirectory,
                    Path.GetFileName(executable));
                var marker = "fluxy-dirlink-marker-" + Guid.NewGuid().ToString("N");
                var runner = Runner(configured);
                var arguments = OperatingSystem.IsWindows()
                    ? new[] { "/c", $"ping -n 30 127.0.0.1 >nul & rem {marker}" }
                    : new[] { "-c", $"sleep 30; echo {marker}" };
                var started = await runner.StartAsync(
                    new StreamProcessSpec
                    {
                        Arguments = arguments,
                        WorkingDirectory = realDirectory,
                        OutputMarker = marker
                    },
                    TestContext.Current.CancellationToken);
                handle = started;
                Assert.False(started.HasExited);

                var inspection = await WaitForVerifiedAsync(
                    runner,
                    started.Pid,
                    marker,
                    TestContext.Current.CancellationToken);
                Assert.Equal(ManagedProcessState.Verified, inspection.State);
                Assert.False(started.HasExited);

                await runner.TerminateAsync(started.Pid, marker, TestContext.Current.CancellationToken);
                await started.ExitTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
            finally
            {
                if (handle is { HasExited: false })
                {
                    await handle.TerminateAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                }

                if (Directory.Exists(root))
                {
                    Directory.Delete(root, recursive: true);
                }
            }
        }

        [Fact]
        public async Task WindowsEightDotThreeConfiguredPathIsCanonicalizedAndVerified()
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Skip("Windows 8.3 short paths are Windows-only.");
            }

            var command = Environment.GetEnvironmentVariable("ComSpec");

            if (string.IsNullOrWhiteSpace(command) || !File.Exists(command))
            {
                Assert.Skip("cmd.exe is not available for the 8.3 child test.");
            }

            var directory = Path.Combine(
                Path.GetTempPath(),
                "fluxy-eight-dot-three-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            var longPath = Path.Combine(
                directory,
                "fluxy-ffmpeg-managed-copy-" + Guid.NewGuid().ToString("N") + ".exe");
            IStreamProcessHandle? handle = null;

            try
            {
                File.Copy(command, longPath);
                var shortPath = GetShortPath(longPath);

                if (shortPath is null
                    || string.Equals(shortPath, longPath, StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Skip("The temporary volume has no distinct 8.3 short name for this path.");
                }

                var marker = "fluxy-short-marker-" + Guid.NewGuid().ToString("N");
                var runner = Runner(shortPath);
                var started = await runner.StartAsync(
                    new StreamProcessSpec
                    {
                        Arguments = ["/c", $"ping -n 30 127.0.0.1 >nul & rem {marker}"],
                        WorkingDirectory = directory,
                        OutputMarker = marker
                    },
                    TestContext.Current.CancellationToken);
                handle = started;
                Assert.False(started.HasExited);

                var inspection = await WaitForVerifiedAsync(
                    runner,
                    started.Pid,
                    marker,
                    TestContext.Current.CancellationToken);
                Assert.Equal(ManagedProcessState.Verified, inspection.State);
                Assert.False(started.HasExited);

                await runner.TerminateAsync(started.Pid, marker, TestContext.Current.CancellationToken);
                await started.ExitTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            }
            finally
            {
                if (handle is { HasExited: false })
                {
                    await handle.TerminateAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                }

                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        private static string? GetShortPath(string path)
        {
            var buffer = new StringBuilder(1024);
            var length = GetShortPathName(path, buffer, (uint)buffer.Capacity);

            if (length == 0 || length > buffer.Capacity)
            {
                return null;
            }

            return buffer.ToString(0, (int)length);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetShortPathName(
            string longPath,
            StringBuilder shortPath,
            uint bufferLength);

        [Fact]
        public async Task WindowsRootedPathChildIsVerifiedByImagePathAndMarkerThenTerminated()
        {
            if (!OperatingSystem.IsWindows())
            {
                Assert.Skip("Rooted Windows path child verification is Windows-only in this test.");
            }

            var command = Environment.GetEnvironmentVariable("ComSpec");

            if (string.IsNullOrWhiteSpace(command) || !File.Exists(command))
            {
                Assert.Skip("cmd.exe is not available for the rooted child test.");
            }

            var marker = "fluxy-marker-" + Guid.NewGuid().ToString("N");
            var runner = Runner(command);
            var working = Path.GetTempPath();
            var spec = new StreamProcessSpec
            {
                Arguments = ["/c", $"ping -n 30 127.0.0.1 >nul & rem {marker}"],
                WorkingDirectory = working,
                OutputMarker = marker
            };

            var handle = await runner.StartAsync(spec, TestContext.Current.CancellationToken);
            Assert.False(handle.HasExited);

            try
            {
                var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
                ManagedProcessInspection inspection;

                do
                {
                    inspection = await runner.InspectAsync(handle.Pid, marker, TestContext.Current.CancellationToken);

                    if (inspection.State is ManagedProcessState.Verified)
                    {
                        break;
                    }

                    await Task.Delay(50, TestContext.Current.CancellationToken);
                }
                while (DateTimeOffset.UtcNow < deadline);

                Assert.Equal(ManagedProcessState.Verified, inspection.State);

                var wrongMarker = await runner.InspectAsync(
                    handle.Pid,
                    "another-marker",
                    TestContext.Current.CancellationToken);
                Assert.Equal(ManagedProcessState.NotVerified, wrongMarker.State);

                await runner.TerminateAsync(handle.Pid, marker, TestContext.Current.CancellationToken);
                await handle.ExitTask.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
                Assert.True(handle.HasExited);
            }
            finally
            {
                if (!handle.HasExited)
                {
                    await handle.TerminateAsync(TimeSpan.FromSeconds(1), TestContext.Current.CancellationToken);
                }
            }
        }
    }
}
