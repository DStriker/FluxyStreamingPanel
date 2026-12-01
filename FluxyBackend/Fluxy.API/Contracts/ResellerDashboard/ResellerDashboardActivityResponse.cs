namespace Fluxy.API.Contracts.ResellerDashboard
{
    /// <summary>
    /// One recent entry of the reseller's user log, as the dashboard's activity list draws it.
    /// </summary>
    /// <remarks>
    /// <c>recordType</c> is the snake_case wire name the user-log surface already uses, so a client
    /// never has to learn a second vocabulary for the same fact. The network an entry came from is
    /// deliberately absent: the activity list draws the event, its outcome and its sentence and
    /// nothing else.
    /// </remarks>
    public sealed record ResellerDashboardActivityResponse
    {
        /// <summary>Identifier of the log entry, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Which kind of event the entry records, as its snake_case wire name.</summary>
        public required string RecordType { get; init; }

        /// <summary>Whether the attempt ended successfully.</summary>
        public required bool IsSuccess { get; init; }

        /// <summary>English sentence describing the event.</summary>
        public required string Description { get; init; }

        /// <summary>When the entry was written.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
