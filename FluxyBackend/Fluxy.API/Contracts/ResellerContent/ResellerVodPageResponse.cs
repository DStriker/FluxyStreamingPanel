namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>One page of the reseller on-demand table.</summary>
    public sealed record ResellerVodPageResponse
    {
        /// <summary>The videos this page holds, in the requested order.</summary>
        public required IReadOnlyList<ResellerVodItemResponse> Items { get; init; }

        /// <summary>How many videos the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many videos one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
