namespace Fluxy.DataAccess.Infrastructure.Firewall
{
    /// <summary>
    /// Exit code and streams of one completed firewall command.
    /// </summary>
    internal sealed record FirewallProcessResult
    {
        /// <summary>Process exit code.</summary>
        public required int ExitCode { get; init; }

        /// <summary>Standard output collected from the process.</summary>
        public required string StandardOutput { get; init; }

        /// <summary>Standard error collected from the process.</summary>
        public required string StandardError { get; init; }
    }
}
