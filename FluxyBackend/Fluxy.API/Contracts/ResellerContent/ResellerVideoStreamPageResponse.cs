namespace Fluxy.API.Contracts.ResellerContent
{
    /// <summary>One page of the reseller video streams table.</summary>
    public sealed record ResellerVideoStreamPageResponse
    {
        /// <summary>The streams this page holds, in the requested order.</summary>
        public required IReadOnlyList<ResellerVideoStreamItemResponse> Items { get; init; }

        /// <summary>How many streams the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many streams one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
