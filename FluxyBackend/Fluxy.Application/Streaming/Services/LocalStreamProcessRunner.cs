using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Fluxy.Application.Streaming.Utils;
using Fluxy.Core.Streaming.Enums;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Streaming.Models;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streaming.Outcomes;
using Microsoft.Extensions.Logging;

namespace Fluxy.Application.Streaming.Services
{
    /// <summary>
    /// The production local-first runner of managed ffmpeg child processes.
    /// </summary>
    /// <remarks>
    /// Every child starts with <c>UseShellExecute = false</c> and one
    /// <c>ProcessStartInfo.ArgumentList</c> element per argument; no shell ever sees a command
    /// string. The probe accepts only the exact FFmpeg 9.1 version line. Inspection requires
    /// both the configured executable image and the unique output marker before a persisted PID
    /// may be killed. stdout/stderr are drained asynchronously into bounded tails so a child
    /// cannot deadlock on a full pipe.
    /// </remarks>
    public sealed class LocalStreamProcessRunner : IStreamProcessRunner
    {
        private readonly StreamingOptions _options;
        private readonly TimeProvider _time;
        private readonly ILogger<LocalStreamProcessRunner> _logger;

        /// <summary>
        /// Initializes a new instance of the <see cref="LocalStreamProcessRunner"/> class.
        /// </summary>
        public LocalStreamProcessRunner(
            StreamingOptions options,
            TimeProvider time,
            ILogger<LocalStreamProcessRunner> logger)
        {
            _options = options;
            _time = time;
            _logger = logger;
        }

        /// <inheritdoc />
        public async Task<FfmpegAvailability> CheckAsync(CancellationToken cancellationToken = default)
        {
            var info = new ProcessStartInfo
            {
                FileName = _options.FfmpegPath,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            info.ArgumentList.Add("-version");

            Process process;

            try
            {
                process = Process.Start(info)
                    ?? throw new InvalidOperationException("The ffmpeg probe process did not start.");
            }
            catch (Exception exception) when (exception is Win32Exception
                or FileNotFoundException
                or InvalidOperationException)
            {
                _logger.LogWarning(
                    "The configured ffmpeg executable could not be started ({ErrorType}).",
                    exception.GetType().Name);
                return FfmpegAvailability.Missing();
            }

            var timeout = TimeSpan.FromSeconds(Math.Max(1, _options.FfmpegProbeTimeoutSeconds));

            try
            {
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                using var timer = _time.CreateTimer(
                    _ =>
                    {
                        try
                        {
                            linked.Cancel();
                        }
                        catch (ObjectDisposedException)
                        {
                        }
                    },
                    null,
                    timeout,
                    Timeout.InfiniteTimeSpan);

                var stdoutLine = process.StandardOutput.ReadLineAsync();
                var stderrLine = process.StandardError.ReadLineAsync();

                var delay = Task.Delay(Timeout.InfiniteTimeSpan, _time, linked.Token);
                var first = await Task.WhenAny(stdoutLine, delay);

                if (first != stdoutLine)
                {
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new OperationCanceledException(cancellationToken);
                    }

                    await KillQuietlyAsync(process);
                    _ = ObserveAsync(stdoutLine);
                    _ = ObserveAsync(stderrLine);
                    process.Dispose();
                    return FfmpegAvailability.ProbeFailed();
                }

                var line = await stdoutLine;

                if (string.IsNullOrWhiteSpace(line))
                {
                    var stderrWinner = await Task.WhenAny(stderrLine, delay);

                    if (stderrWinner == stderrLine)
                    {
                        line = await stderrLine;
                    }
                }

                var (reason, detected) = FfmpegVersionProbe.Classify(line);

                try
                {
                    await process.WaitForExitAsync(linked.Token);
                }
                catch (OperationCanceledException)
                {
                    await KillQuietlyAsync(process);
                }

                if (process.HasExited)
                {
                    process.Dispose();
                }
                else
                {
                    try
                    {
                        process.Dispose();
                    }
                    catch (Exception exception) when (exception is InvalidOperationException
                        or ObjectDisposedException)
                    {
                    }
                }

                return reason switch
                {
                    FfmpegAvailabilityReason.None => FfmpegAvailability.Ok(detected!),
                    FfmpegAvailabilityReason.VersionMismatch => FfmpegAvailability.VersionMismatch(detected),
                    _ => FfmpegAvailability.ProbeFailed()
                };
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                await KillQuietlyAsync(process);
                process.Dispose();
                throw;
            }
            catch (Exception exception)
            {
                _logger.LogWarning(
                    "The ffmpeg version probe failed ({ErrorType}).",
                    exception.GetType().Name);
                await KillQuietlyAsync(process);
                process.Dispose();
                return FfmpegAvailability.ProbeFailed();
            }
        }

        private static async Task ObserveAsync(Task? task)
        {
            if (task is null)
            {
                return;
            }

            try
            {
                await task;
            }
            catch (Exception exception) when (exception is IOException
                or ObjectDisposedException
                or OperationCanceledException)
            {
            }
        }

        /// <inheritdoc />
        public Task<IStreamProcessHandle> StartAsync(
            StreamProcessSpec spec,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var info = new ProcessStartInfo
            {
                FileName = _options.FfmpegPath,
                WorkingDirectory = spec.WorkingDirectory,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            foreach (var argument in spec.Arguments)
            {
                info.ArgumentList.Add(argument);
            }

            var process = Process.Start(info)
                ?? throw new InvalidOperationException("The managed ffmpeg process did not start.");

            try
            {
                // -nostdin is also in the argument list; closing the pipe prevents a child from
                // ever blocking on standard input.
                process.StandardInput.Close();
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException)
            {
            }

            var handle = new Handle(process, _logger);

            return Task.FromResult<IStreamProcessHandle>(handle);
        }

        /// <inheritdoc />
        public Task<ManagedProcessInspection> InspectAsync(
            int pid,
            string outputMarker,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (pid <= 0)
            {
                return Task.FromResult(ManagedProcessInspection.Missing(pid));
            }

            if (OperatingSystem.IsLinux())
            {
                return Task.FromResult(InspectLinux(pid, outputMarker));
            }

            return Task.FromResult(InspectPortable(pid, outputMarker));
        }

        /// <inheritdoc />
        public async Task TerminateAsync(
            int pid,
            string outputMarker,
            CancellationToken cancellationToken = default)
        {
            var inspection = await InspectAsync(pid, outputMarker, cancellationToken);

            if (inspection.State != ManagedProcessState.Verified)
            {
                return;
            }

            try
            {
                using var process = Process.GetProcessById(pid);
                process.Kill(entireProcessTree: true);

                using var timeout = new CancellationTokenSource(
                    TimeSpan.FromSeconds(Math.Max(1, _options.StopGraceSeconds)));

                try
                {
                    await process.WaitForExitAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    _logger.LogWarning(
                        "Managed ffmpeg process {Pid} did not exit after being killed.",
                        pid);
                }
            }
            catch (Exception exception) when (exception is ArgumentException
                or InvalidOperationException
                or Win32Exception)
            {
                // The process exited between inspection and kill; nothing to do.
            }
        }

        private ManagedProcessInspection InspectLinux(int pid, string outputMarker)
        {
            var proc = $"/proc/{pid}";

            if (!Directory.Exists(proc))
            {
                return ManagedProcessInspection.Missing(pid);
            }

            try
            {
                var cmdlineBytes = File.ReadAllBytes(Path.Combine(proc, "cmdline"));

                if (cmdlineBytes.Length == 0)
                {
                    return ManagedProcessInspection.NotVerified(pid);
                }

                var commandLine = System.Text.Encoding.UTF8
                    .GetString(cmdlineBytes)
                    .TrimEnd('\0');
                var arguments = commandLine.Split('\0', StringSplitOptions.RemoveEmptyEntries);

                if (!arguments.Any(argument =>
                    argument.Contains(outputMarker, StringComparison.Ordinal)))
                {
                    return ManagedProcessInspection.NotVerified(pid);
                }

                var executable = ResolveLinuxExecutable(proc);

                if (executable is null
                    || !MatchesExecutable(executable, Path.IsPathRooted(executable)))
                {
                    return ManagedProcessInspection.NotVerified(pid);
                }

                return ManagedProcessInspection.Verified(pid);
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or ArgumentException)
            {
                return ManagedProcessInspection.NotVerified(pid);
            }
        }

        private ManagedProcessInspection InspectPortable(int pid, string outputMarker)
        {
            Process process;

            try
            {
                process = Process.GetProcessById(pid);
            }
            catch (ArgumentException)
            {
                return ManagedProcessInspection.Missing(pid);
            }
            catch (InvalidOperationException)
            {
                return ManagedProcessInspection.Missing(pid);
            }

            using (process)
            {
                string image;
                var imageIsPath = false;

                try
                {
                    var modulePath = process.MainModule?.FileName;

                    if (!string.IsNullOrWhiteSpace(modulePath))
                    {
                        image = modulePath;
                        imageIsPath = true;
                    }
                    else
                    {
                        image = process.ProcessName;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException
                    or Win32Exception
                    or NotSupportedException
                    or UnauthorizedAccessException)
                {
                    try
                    {
                        image = process.ProcessName;
                    }
                    catch (Exception inner) when (inner is InvalidOperationException
                        or Win32Exception
                        or NotSupportedException)
                    {
                        return ManagedProcessInspection.Missing(pid);
                    }
                }

                if (!MatchesExecutable(image, imageIsPath))
                {
                    return ManagedProcessInspection.NotVerified(pid);
                }

                if (!WindowsProcessCommandLineReader.TryRead(pid, out var commandLine))
                {
                    // The OS did not expose a command line; an unverified live process is never
                    // blindly killed.
                    return ManagedProcessInspection.NotVerified(pid);
                }

                return commandLine.Contains(outputMarker, StringComparison.Ordinal)
                    ? ManagedProcessInspection.Verified(pid)
                    : ManagedProcessInspection.NotVerified(pid);
            }
        }

        private static string? ResolveLinuxExecutable(string proc)
        {
            try
            {
                var target = File.ResolveLinkTarget(Path.Combine(proc, "exe"), returnFinalTarget: true);

                if (target is not null)
                {
                    return target.FullName;
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
            }

            try
            {
                return File.ReadAllText(Path.Combine(proc, "comm")).Trim();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        private bool MatchesExecutable(string image, bool imageIsPath)
        {
            var configured = _options.FfmpegPath?.Trim() ?? string.Empty;

            if (configured.Length == 0)
            {
                return false;
            }

            var comparison = OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (Path.IsPathRooted(configured))
            {
                if (imageIsPath)
                {
                    return string.Equals(
                        CanonicalizeExecutablePath(configured),
                        CanonicalizeExecutablePath(image),
                        comparison);
                }

                // The OS exposed only the process image name (no path): compare the normalized
                // stem so a rooted Windows path such as C:\tools\ffmpeg.exe still matches the
                // process name ffmpeg; the command-line output marker remains required.
                var configuredStem = Path.GetFileNameWithoutExtension(Path.GetFileName(configured));
                var imageStem = Path.GetFileNameWithoutExtension(Path.GetFileName(image));

                return string.Equals(configuredStem, imageStem, comparison);
            }

            var configuredName = Path.GetFileName(configured);
            var imageName = Path.GetFileName(image);

            if (string.Equals(configuredName, imageName, comparison))
            {
                return true;
            }

            return string.Equals(
                Path.GetFileNameWithoutExtension(configuredName),
                Path.GetFileNameWithoutExtension(imageName),
                comparison);
        }

        private static string NormalizeExecutablePath(string path)
        {
            try
            {
                var full = Path.GetFullPath(path.Trim());

                if (OperatingSystem.IsWindows()
                    && !full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    && !Path.HasExtension(full))
                {
                    full += ".exe";
                }

                return full;
            }
            catch (Exception exception) when (exception is ArgumentException
                or IOException
                or NotSupportedException
                or PathTooLongException)
            {
                return path.Trim();
            }
        }

        /// <summary>
        /// Canonicalizes an existing rooted executable path through symlinks and Windows 8.3
        /// short names so a configured link and the OS main-module/`/proc/<pid>/exe` target
        /// compare equal.
        /// </summary>
        private static string CanonicalizeExecutablePath(string path)
        {
            var full = NormalizeExecutablePath(path);

            try
            {
                if (File.Exists(full))
                {
                    if (OperatingSystem.IsWindows())
                    {
                        var finalPath = TryGetFinalPathByHandle(full);

                        if (!string.IsNullOrEmpty(finalPath))
                        {
                            return NormalizeExecutablePath(finalPath);
                        }
                    }
                    else if (OperatingSystem.IsLinux())
                    {
                        var realPath = TryRealPath(full);

                        if (!string.IsNullOrEmpty(realPath))
                        {
                            return realPath;
                        }
                    }

                    var target = File.ResolveLinkTarget(full, returnFinalTarget: true);

                    if (target is not null)
                    {
                        full = NormalizeExecutablePath(target.FullName);
                    }
                }
            }
            catch (Exception exception) when (exception is IOException
                or UnauthorizedAccessException
                or NotSupportedException
                or ArgumentException)
            {
            }

            if (OperatingSystem.IsWindows())
            {
                var longPath = TryGetLongPathName(full);

                if (!string.IsNullOrEmpty(longPath))
                {
                    full = longPath;
                }
            }

            return full;
        }

        private static string? TryGetFinalPathByHandle(string path)
        {
            var handle = IntPtr.Zero;

            try
            {
                handle = CreateFileW(
                    path,
                    0,
                    FileShare.ReadWrite | FileShare.Delete,
                    IntPtr.Zero,
                    FileMode.Open,
                    FileAttributes.Normal,
                    IntPtr.Zero);

                if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                {
                    return null;
                }

                var buffer = new StringBuilder(1024);
                var length = GetFinalPathNameByHandleW(
                    handle,
                    buffer,
                    (uint)buffer.Capacity,
                    0);

                if (length == 0 || length > buffer.Capacity)
                {
                    return null;
                }

                var resolved = buffer.ToString(0, (int)length);

                if (resolved.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
                {
                    resolved = @"\\" + resolved[8..];
                }
                else if (resolved.StartsWith(@"\\?\", StringComparison.Ordinal))
                {
                    resolved = resolved[4..];
                }

                return resolved;
            }
            catch (Exception exception) when (exception is EntryPointNotFoundException
                or DllNotFoundException
                or ArgumentException)
            {
                return null;
            }
            finally
            {
                if (handle != IntPtr.Zero && handle != new IntPtr(-1))
                {
                    CloseHandle(handle);
                }
            }
        }

        private static string? TryRealPath(string path)
        {
            try
            {
                var pointer = realpath(path, IntPtr.Zero);

                if (pointer == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    return Marshal.PtrToStringUTF8(pointer);
                }
                finally
                {
                    free(pointer);
                }
            }
            catch (Exception exception) when (exception is EntryPointNotFoundException
                or DllNotFoundException)
            {
                return null;
            }
        }

        private static string? TryGetLongPathName(string path)
        {
            try
            {
                if (!File.Exists(path))
                {
                    return null;
                }

                var buffer = new StringBuilder(1024);
                var length = GetLongPathName(path, buffer, (uint)buffer.Capacity);

                if (length == 0)
                {
                    return null;
                }

                if (length > buffer.Capacity)
                {
                    buffer = new StringBuilder((int)length + 1);
                    length = GetLongPathName(path, buffer, (uint)buffer.Capacity);

                    if (length == 0)
                    {
                        return null;
                    }
                }

                return buffer.ToString(0, (int)length);
            }
            catch (Exception exception) when (exception is EntryPointNotFoundException
                or DllNotFoundException
                or ArgumentException)
            {
                return null;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetLongPathName(
            string shortPath,
            StringBuilder longPath,
            uint bufferLength);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateFileW(
            string fileName,
            uint desiredAccess,
            FileShare shareMode,
            IntPtr securityAttributes,
            FileMode creationDisposition,
            FileAttributes flagsAndAttributes,
            IntPtr templateFile);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(
            IntPtr file,
            StringBuilder path,
            uint pathLength,
            uint flags);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("libc", SetLastError = true)]
        private static extern IntPtr realpath(string path, IntPtr resolvedPath);

        [DllImport("libc")]
        private static extern void free(IntPtr pointer);

        private static async Task KillQuietlyAsync(Process process)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception exception) when (exception is InvalidOperationException
                or Win32Exception
                or NotSupportedException)
            {
            }

            await Task.CompletedTask;
        }

        private sealed class Handle : IStreamProcessHandle
        {
            private const int TailLength = 4096;
            private readonly Process _process;
            private readonly ILogger _logger;
            private readonly Task _stdoutDrain;
            private readonly Task _stderrDrain;
            private readonly Task<int> _exitTask;
            private int _exited;

            public Handle(Process process, ILogger logger)
            {
                _process = process;
                _logger = logger;
                Pid = process.Id;
                _stdoutDrain = DrainAsync(process.StandardOutput);
                _stderrDrain = DrainAsync(process.StandardError);
                _exitTask = WaitForExitAsync();
            }

            public int Pid { get; }

            public Task<int> ExitTask => _exitTask;

            public bool HasExited
            {
                get
                {
                    if (Volatile.Read(ref _exited) == 1)
                    {
                        return true;
                    }

                    try
                    {
                        return _process.HasExited;
                    }
                    catch (Exception exception) when (exception is InvalidOperationException
                        or ObjectDisposedException)
                    {
                        return true;
                    }
                }
            }

            public async Task TerminateAsync(
                TimeSpan grace,
                CancellationToken cancellationToken = default)
            {
                if (HasExited)
                {
                    return;
                }

                try
                {
                    using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    linked.CancelAfter(grace < TimeSpan.Zero ? TimeSpan.Zero : grace);

                    try
                    {
                        await _exitTask.WaitAsync(linked.Token);
                        return;
                    }
                    catch (OperationCanceledException)
                    {
                    }
                }
                finally
                {
                }

                try
                {
                    if (!HasExited)
                    {
                        _process.Kill(entireProcessTree: true);
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException
                    or Win32Exception
                    or NotSupportedException
                    or ObjectDisposedException)
                {
                }

                try
                {
                    using var killTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    await _exitTask.WaitAsync(killTimeout.Token);
                }
                catch (Exception exception) when (exception is OperationCanceledException
                    or InvalidOperationException)
                {
                    _logger.LogWarning(
                        "Managed ffmpeg process {Pid} could not be confirmed exited after kill.",
                        Pid);
                }
            }

            private async Task<int> WaitForExitAsync()
            {
                try
                {
                    await _process.WaitForExitAsync();
                }
                catch (Exception exception) when (exception is InvalidOperationException
                    or ObjectDisposedException)
                {
                }

                try
                {
                    await Task.WhenAll(_stdoutDrain, _stderrDrain);
                }
                catch (Exception exception) when (exception is IOException or ObjectDisposedException)
                {
                }

                int exitCode;

                try
                {
                    exitCode = _process.ExitCode;
                }
                catch (Exception exception) when (exception is InvalidOperationException
                    or ObjectDisposedException)
                {
                    exitCode = -1;
                }

                try
                {
                    _process.Dispose();
                }
                catch (Exception exception) when (exception is InvalidOperationException
                    or ObjectDisposedException)
                {
                }

                Interlocked.Exchange(ref _exited, 1);

                _logger.LogDebug(
                    "Managed ffmpeg process {Pid} exited with code {ExitCode}.",
                    Pid,
                    exitCode);

                return exitCode;
            }

            private static async Task DrainAsync(StreamReader reader)
            {
                var tail = new Queue<char>(TailLength);

                try
                {
                    var buffer = new char[1024];
                    int read;

                    while ((read = await reader.ReadAsync(buffer.AsMemory())) > 0)
                    {
                        for (var index = 0; index < read; index++)
                        {
                            if (tail.Count == TailLength)
                            {
                                tail.Dequeue();
                            }

                            tail.Enqueue(buffer[index]);
                        }
                    }
                }
                catch (Exception exception) when (exception is IOException or ObjectDisposedException)
                {
                }

                _ = tail.Count;
            }
        }
    }
}
