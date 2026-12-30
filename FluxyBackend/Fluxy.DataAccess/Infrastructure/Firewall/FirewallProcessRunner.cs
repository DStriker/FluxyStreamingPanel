using System.Diagnostics;
using Fluxy.Core.Security.Models;

namespace Fluxy.DataAccess.Infrastructure.Firewall
{
    /// <summary>
    /// Runs one parameterized firewall command without a shell.
    /// </summary>
    /// <remarks>
    /// <see cref="ProcessStartInfo.ArgumentList"/> keeps every argument a distinct token, and a
    /// platform that needs an address inside its script receives it through a child-process
    /// environment variable instead of command text.
    /// </remarks>
    internal static class FirewallProcessRunner
    {
        /// <summary>Runs one command and collects its exit code and streams.</summary>
        public static async Task<FirewallProcessResult> RunAsync(
            FirewallCommand command,
            CancellationToken cancellationToken)
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = command.FileName,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            foreach (var argument in command.Arguments)
            {
                startInfo.ArgumentList.Add(argument);
            }

            if (command.EnvironmentVariable is not null && command.EnvironmentValue is not null)
            {
                startInfo.Environment[command.EnvironmentVariable] = command.EnvironmentValue;
            }

            using var process = new Process { StartInfo = startInfo };

            process.Start();

            var standardOutput = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var standardError = process.StandardError.ReadToEndAsync(cancellationToken);

            await process.WaitForExitAsync(cancellationToken);

            return new FirewallProcessResult
            {
                ExitCode = process.ExitCode,
                StandardOutput = await standardOutput,
                StandardError = await standardError
            };
        }
    }
}
