namespace Fluxy.Core.Portal.Rows
{
    /// <summary>Projection of one stored programme guide row for the portal EPG actions.</summary>
    public sealed record PortalProgrammeRow
    {
        /// <summary>Programme identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Channel key inside the guide source, as stored.</summary>
        public required string ChannelId { get; init; }

        /// <summary>Programme title.</summary>
        public required string Title { get; init; }

        /// <summary>Programme description, or null.</summary>
        public string? Description { get; init; }

        /// <summary>Moment the programme starts.</summary>
        public required DateTimeOffset StartDate { get; init; }

        /// <summary>Moment the programme ends.</summary>
        public required DateTimeOffset EndDate { get; init; }
    }
}
