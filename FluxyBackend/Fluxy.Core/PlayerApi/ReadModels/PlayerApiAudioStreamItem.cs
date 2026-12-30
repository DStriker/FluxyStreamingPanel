namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// One visible running audio stream in a Player API list.
    /// </summary>
    public sealed record PlayerApiAudioStreamItem
    {
        /// <summary>Stream identifier.</summary>
        public required Guid Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }

        /// <summary>Icon address, or null.</summary>
        public string? Logo { get; init; }

        /// <summary>Category the stream is filed under.</summary>
        public required Guid CategoryId { get; init; }

        /// <summary>Creation timestamp from the existing audit column.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
