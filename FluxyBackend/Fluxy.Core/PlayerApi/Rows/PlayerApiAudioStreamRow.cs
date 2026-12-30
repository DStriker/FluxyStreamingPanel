namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// Projection of one visible running audio stream.
    /// </summary>
    public sealed record PlayerApiAudioStreamRow
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Icon address, or null.</summary>
        public string? LogoUrl { get; init; }

        /// <summary>Category identifier.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Creation timestamp from the audit column.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
