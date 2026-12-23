namespace Fluxy.Core.Content.ReadModels
{
    /// <summary>
    /// One bouquet as the client catalogue names it, with the active content it holds.
    /// </summary>
    /// <remarks>
    /// Only active content counts: a stopped stream, an inactive video or a disabled series is
    /// not offered to a client and is not part of the package's size. The bouquet's own
    /// memberships, positions and any server relation are deliberately absent.
    /// </remarks>
    public sealed record ClientBouquetItem
    {
        /// <summary>Identifier of the bouquet.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name of the bouquet.</summary>
        public required string Name { get; init; }

        /// <summary>How many active video streams the bouquet holds.</summary>
        public required int VideoStreamCount { get; init; }

        /// <summary>How many active audio streams the bouquet holds.</summary>
        public required int AudioStreamCount { get; init; }

        /// <summary>How many active on-demand videos the bouquet holds.</summary>
        public required int VideoOnDemandCount { get; init; }

        /// <summary>How many active series the bouquet holds.</summary>
        public required int SeriesCount { get; init; }
    }
}
