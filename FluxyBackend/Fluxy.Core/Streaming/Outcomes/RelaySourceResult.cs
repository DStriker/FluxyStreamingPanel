namespace Fluxy.Core.Streaming.Outcomes
{
    /// <summary>
    /// The result of trying one configured source: whether it answered, which configured source
    /// was selected and the final upstream status code.
    /// </summary>
    public sealed record RelaySourceResult
    {
        /// <summary>Whether the source produced an acceptable response.</summary>
        public required bool Succeeded { get; init; }

        /// <summary>Configured source that was attempted, kept for ActiveSource selection.</summary>
        public string? Source { get; init; }

        /// <summary>Final upstream status after redirects, when a response was received.</summary>
        public int? StatusCode { get; init; }

        /// <summary>A source that failed before any bytes were delivered.</summary>
        public static RelaySourceResult Failed(string? source, int? statusCode = null)
            => new() { Succeeded = false, Source = source, StatusCode = statusCode };

        /// <summary>A source that answered and was selected.</summary>
        public static RelaySourceResult Selected(string source, int statusCode)
            => new() { Succeeded = true, Source = source, StatusCode = statusCode };
    }
}
