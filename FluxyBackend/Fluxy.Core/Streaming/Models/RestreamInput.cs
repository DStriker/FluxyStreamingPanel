namespace Fluxy.Core.Streaming.Models
{
    /// <summary>
    /// The stream's admin-configured restream input settings projected for the argument builder.
    /// </summary>
    public sealed record RestreamInput
    {
        /// <summary>User agent sent on relayed requests, or null.</summary>
        public string? UserAgent { get; init; }

        /// <summary>Proxy address, or null.</summary>
        public string? Proxy { get; init; }

        /// <summary>Cookie header value, or null.</summary>
        public string? Cookies { get; init; }

        /// <summary>Raw extra header lines as typed by the operator, or null.</summary>
        public string? Headers { get; init; }

        /// <summary>No restream settings.</summary>
        public static RestreamInput Empty { get; } = new();
    }
}
