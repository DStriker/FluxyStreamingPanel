namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>One page of the reseller episode table of one series.</summary>
    public sealed record ResellerEpisodePageResponse
    {
        /// <summary>The episodes this page holds, in the requested order.</summary>
        public required IReadOnlyList<ResellerEpisodeItemResponse> Items { get; init; }

        /// <summary>How many episodes the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many episodes one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
