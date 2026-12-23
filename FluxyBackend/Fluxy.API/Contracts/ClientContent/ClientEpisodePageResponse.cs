namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>One page of active episodes of one active series.</summary>
    public sealed record ClientEpisodePageResponse
    {
        /// <summary>The episodes this page holds, in the requested order.</summary>
        public required IReadOnlyList<ClientEpisodeItemResponse> Items { get; init; }

        /// <summary>How many active episodes the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many episodes one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
