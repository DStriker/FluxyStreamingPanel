using System.Runtime.InteropServices;

namespace Fluxy.Application.Streaming.Utils
{
    /// <summary>
    /// Reads another process's command line on Windows through the native process information
    /// API, without invoking a shell or WMI.
    /// </summary>
    /// <remarks>
    /// Used only to verify a persisted PID before startup reconciliation considers killing it.
    /// A failure to read means the PID is unverified and is never killed.
    /// </remarks>
    internal static class WindowsProcessCommandLineReader
    {
        private const int ProcessCommandLineInformation = 60;
        private const uint ProcessQueryLimitedInformation = 0x1000;
        private const uint ProcessVmRead = 0x0010;

        /// <summary>Reads the command line of a live process, or returns false when unavailable.</summary>
        /// <param name="pid">Process identifier.</param>
        /// <param name="commandLine">Command line when read.</param>
        public static bool TryRead(int pid, out string commandLine)
        {
            commandLine = string.Empty;

            if (!OperatingSystem.IsWindows())
            {
                return false;
            }

            var handle = IntPtr.Zero;
            var buffer = IntPtr.Zero;

            try
            {
                handle = OpenProcess(ProcessQueryLimitedInformation | ProcessVmRead, false, pid);

                if (handle == IntPtr.Zero)
                {
                    return false;
                }

                var status = NtQueryInformationProcess(
                    handle,
                    ProcessCommandLineInformation,
                    IntPtr.Zero,
                    0,
                    out var required);

                if (required <= 0)
                {
                    return false;
                }

                buffer = Marshal.AllocHGlobal(required);

                status = NtQueryInformationProcess(
                    handle,
                    ProcessCommandLineInformation,
                    buffer,
                    required,
                    out _);

                if (status != 0)
                {
                    return false;
                }

                var length = (int)Marshal.ReadInt16(buffer);

                if (length <= 0)
                {
                    return false;
                }

                var textPointer = Marshal.ReadIntPtr(buffer, IntPtr.Size == 8 ? 8 : 4);
                var textLength = length / 2;

                if (textPointer >= buffer && textPointer.ToInt64() < buffer.ToInt64() + required)
                {
                    var value = Marshal.PtrToStringUni(textPointer, textLength);
                    commandLine = value ?? string.Empty;
                    return commandLine.Length > 0;
                }

                var bytes = new byte[length];
                var read = ReadProcessMemory(handle, textPointer, bytes, length, out var readBytes)
                    && readBytes == length;

                if (!read)
                {
                    return false;
                }

                commandLine = System.Text.Encoding.Unicode.GetString(bytes);
                return commandLine.Length > 0;
            }
            catch (Exception exception) when (exception is EntryPointNotFoundException
                or DllNotFoundException
                or InvalidOperationException
                or ArgumentException)
            {
                return false;
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }

                if (handle != IntPtr.Zero)
                {
                    CloseHandle(handle);
                }
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint desiredAccess, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(
            IntPtr processHandle,
            int processInformationClass,
            IntPtr processInformation,
            int processInformationLength,
            out int returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(
            IntPtr process,
            IntPtr baseAddress,
            byte[] buffer,
            int size,
            out IntPtr bytesRead);
    }
}
