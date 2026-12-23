using Fluxy.Core.Series.Enums;

namespace Fluxy.Core.Series.ReadModels
{
    /// <summary>
    /// One row of the reseller episode table: the safe columns only.
    /// </summary>
    /// <remarks>
    /// Source and image address are deliberately absent: the reseller surface never hands a
    /// client a playback path or a media address, so the projection cannot carry one even by
    /// accident.
    /// </remarks>
    public sealed record ResellerEpisodeListItem
    {
        /// <summary>Identifier of the episode.</summary>
        public required Guid Id { get; init; }

        /// <summary>Series the episode belongs to.</summary>
        public required Guid SeriesId { get; init; }

        /// <summary>Season the episode belongs to.</summary>
        public required int SeasonNumber { get; init; }

        /// <summary>Number of the episode inside its season.</summary>
        public required int EpisodeNumber { get; init; }

        /// <summary>Display name, or null.</summary>
        public string? Name { get; init; }

        /// <summary>Whether the episode is published or disabled.</summary>
        public required EpisodeStatus Status { get; init; }

        /// <summary>How the episode is delivered.</summary>
        public required EpisodeType Type { get; init; }

        /// <summary>Release date, or null.</summary>
        public DateOnly? ReleaseDate { get; init; }

        /// <summary>Rating from 0 to 10, or null.</summary>
        public decimal? Rating { get; init; }
    }
}
