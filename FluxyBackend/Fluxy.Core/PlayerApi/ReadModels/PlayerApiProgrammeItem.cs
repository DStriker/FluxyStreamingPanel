namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// One programme of the Player API's canonical schedule shape, used by both full and short
    /// EPG.
    /// </summary>
    public sealed record PlayerApiProgrammeItem
    {
        /// <summary>Programme row identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Raw stored channel key.</summary>
        public required string ChannelId { get; init; }

        /// <summary>Resolved XMLTV channel id, matching the public guide and writer.</summary>
        public required string EpgChannelId { get; init; }

        /// <summary>Programme title.</summary>
        public required string Title { get; init; }

        /// <summary>Programme language, or null.</summary>
        public string? Lang { get; init; }

        /// <summary>Start instant.</summary>
        public required DateTimeOffset StartDate { get; init; }

        /// <summary>End instant.</summary>
        public required DateTimeOffset EndDate { get; init; }

        /// <summary>Description, or null.</summary>
        public string? Description { get; init; }

        /// <summary>Whether the requested stream keeps an archive.</summary>
        public required bool ChannelHasArchive { get; init; }
    }
}
