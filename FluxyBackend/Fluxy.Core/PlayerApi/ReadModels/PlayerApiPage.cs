namespace Fluxy.Core.PlayerApi.ReadModels
{
    /// <summary>
    /// The wire shape of every paginated Player API list: the current page, the normalized
    /// paging request and the total count before paging.
    /// </summary>
    /// <typeparam name="T">Item shape of the list.</typeparam>
    public sealed record PlayerApiPage<T>
    {
        /// <summary>Items of the requested page; empty past the end.</summary>
        public required IReadOnlyList<T> Items { get; init; }

        /// <summary>Normalized one-based page number echoed to the client.</summary>
        public required int Page { get; init; }

        /// <summary>Normalized page size echoed to the client.</summary>
        public required int Limit { get; init; }

        /// <summary>Filtered count before paging.</summary>
        public required int Total { get; init; }
    }
}
