namespace Fluxy.API.Contracts.ResellerLogs
{
    /// <summary>
    /// One row of the reseller's own user log: which event it was, whether it worked, and where it
    /// came from.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The row is always about the subject of the presented token.</b> The account identifier
    /// and the login name the admin surface resolves are therefore absent: an event of one's own
    /// account needs neither repeated.
    /// </para>
    /// <para>
    /// <see cref="RecordType"/> is the snake_case wire name (<c>login</c>,
    /// <c>password_change</c>, ...), the same vocabulary the filter accepts and the admin user log
    /// answers with.
    /// </para>
    /// </remarks>
    public sealed record ResellerUserLogItemResponse
    {
        /// <summary>Identifier of the log entry, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Which kind of event the entry records, as its snake_case wire name.</summary>
        public required string RecordType { get; init; }

        /// <summary>Whether the attempt ended successfully.</summary>
        public required bool IsSuccess { get; init; }

        /// <summary>English sentence describing the event.</summary>
        public required string Description { get; init; }

        /// <summary>Address the event came from, or null.</summary>
        public string? Ip { get; init; }

        /// <summary>Provider the address belonged to, or null.</summary>
        public string? Isp { get; init; }

        /// <summary>Upper-case ISO 3166-1 alpha-2 country of the address, or null.</summary>
        public string? CountryCode { get; init; }

        /// <summary>When the entry was written.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
