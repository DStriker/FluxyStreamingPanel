namespace Fluxy.Core.Security.Models
{
    /// <summary>
    /// A parameterized child-process invocation of one host firewall tool.
    /// </summary>
    /// <remarks>
    /// Every argument arrives through <c>ArgumentList</c> and never through a shell string. When
    /// the platform needs the address in a script (Windows), it is carried in one child-process
    /// environment variable instead of being interpolated into the command text.
    /// </remarks>
    public sealed record FirewallCommand
    {
        /// <summary>Executable file name.</summary>
        public required string FileName { get; init; }

        /// <summary>Arguments passed as distinct process arguments.</summary>
        public required IReadOnlyList<string> Arguments { get; init; }

        /// <summary>Environment variable to set on the child process, when one is needed.</summary>
        public string? EnvironmentVariable { get; init; }

        /// <summary>Value of <see cref="EnvironmentVariable"/>, when one is needed.</summary>
        public string? EnvironmentValue { get; init; }
    }
}
