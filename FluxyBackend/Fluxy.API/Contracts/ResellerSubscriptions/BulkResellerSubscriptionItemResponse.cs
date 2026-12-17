using Fluxy.API.Contracts.Common;

namespace Fluxy.API.Contracts.ResellerSubscriptions
{
    /// <summary>
    /// How one row inside a reseller bulk run ended: the single-row code the client already
    /// knows, plus what the row charged.
    /// </summary>
    /// <remarks>
    /// The admin bulk item carries no charge because an admin row never spends credit; a reseller
    /// row can, and a bulk prolong charges per row, so a mixed selection reports some rows charged
    /// and some refused for a balance. Each <c>code</c> is the code the addressed reseller endpoint
    /// would give for the same row.
    /// </remarks>
    public sealed record BulkResellerSubscriptionItemResponse
    {
        /// <summary>The row this entry is about, as a uuid string.</summary>
        public required string Id { get; init; }

        /// <summary>True when the operation changed that row, or the state it asked for held.</summary>
        public required bool Ok { get; init; }

        /// <summary>Machine readable outcome for this row alone.</summary>
        public required string Code { get; init; }

        /// <summary>English fallback for this row alone.</summary>
        public required string Message { get; init; }

        /// <summary>Rejected fields, when the input was the problem, or null.</summary>
        public IReadOnlyDictionary<string, string[]>? Errors { get; init; }

        /// <summary>Settings the operation cleared, or null when nothing was cleared.</summary>
        public IReadOnlyList<BulkItemWarningResponse>? Warnings { get; init; }

        /// <summary>Credits this row charged; zero when it charged nothing.</summary>
        public required int CreditsCharged { get; init; }
    }
}
