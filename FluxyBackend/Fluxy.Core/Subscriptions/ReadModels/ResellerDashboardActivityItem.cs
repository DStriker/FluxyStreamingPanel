using Fluxy.Core.Users.Enums;

namespace Fluxy.Core.Subscriptions.ReadModels
{
    /// <summary>
    /// One recent entry of the reseller's user log, as the activity list of the dashboard draws it.
    /// </summary>
    /// <remarks>
    /// A projection of <c>UserLogListItem</c> rather than the row itself: the dashboard needs the
    /// event, its outcome and its sentence, and nothing about the network the entry came from.
    /// </remarks>
    public sealed record ResellerDashboardActivityItem
    {
        /// <summary>Identifier of the log entry.</summary>
        public required Guid Id { get; init; }

        /// <summary>Which kind of event the entry records.</summary>
        public required UserLogRecordType RecordType { get; init; }

        /// <summary>Whether the attempt ended successfully.</summary>
        public required bool IsSuccess { get; init; }

        /// <summary>English sentence describing the event.</summary>
        public required string Description { get; init; }

        /// <summary>When the entry was written.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
