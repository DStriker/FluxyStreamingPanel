using System.Text.RegularExpressions;

namespace Fluxy.UnitTests.Architecture
{
    /// <summary>
    /// Source guard for the P3b streaming/transcode services: operational logs carry ids/PIDs/
    /// exit codes and the exception type name only, never the exception object or message.
    /// </summary>
    public sealed class P3bLoggingGuardTests
    {
        private static readonly Regex ExceptionObjectLog = new(
            @"Log(?:Trace|Debug|Information|Warning|Error|Critical)\s*\(\s*exception\s*[,)]",
            RegexOptions.CultureInvariant);

        private static readonly Regex ExceptionMessageLog = new(
            @"Log(?:Trace|Debug|Information|Warning|Error|Critical)\s*\([^;]*exception\.Message",
            RegexOptions.CultureInvariant | RegexOptions.Singleline);

        [Fact]
        public void NewStreamingServicesNeverPassExceptionObjectsOrMessagesToLogs()
        {
            var backend = FindBackendRoot();
            var services = Path.Combine(backend, "Fluxy.Application", "Streaming", "Services");
            var files = Directory.EnumerateFiles(services, "*.cs").ToList();
            Assert.NotEmpty(files);

            foreach (var file in files)
            {
                var text = File.ReadAllText(file);
                Assert.False(
                    ExceptionObjectLog.IsMatch(text),
                    $"{Path.GetFileName(file)} passes an exception object to the logger.");
                Assert.False(
                    ExceptionMessageLog.IsMatch(text),
                    $"{Path.GetFileName(file)} logs exception message text.");
            }
        }

        private static string FindBackendRoot()
        {
            var directory = new DirectoryInfo(AppContext.BaseDirectory);

            while (directory is not null)
            {
                if (File.Exists(Path.Combine(directory.FullName, "FluxyBackend.slnx")))
                {
                    return directory.FullName;
                }

                directory = directory.Parent;
            }

            throw new InvalidOperationException("Could not locate FluxyBackend.slnx above the test output directory.");
        }
    }
}
