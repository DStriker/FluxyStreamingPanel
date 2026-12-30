namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// Projection of one stored programme row for a channel pair.
    /// </summary>
    public sealed record PlayerApiProgrammeRow
    {
        /// <summary>Programme row identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Raw stored channel key.</summary>
        public required string ChannelId { get; init; }

        /// <summary>Programme title.</summary>
        public required string Title { get; init; }

        /// <summary>Programme language, or null.</summary>
        public string? Language { get; init; }

        /// <summary>Start instant.</summary>
        public required DateTimeOffset StartDate { get; init; }

        /// <summary>End instant.</summary>
        public required DateTimeOffset EndDate { get; init; }

        /// <summary>Description, or null.</summary>
        public string? Description { get; init; }
    }
}
