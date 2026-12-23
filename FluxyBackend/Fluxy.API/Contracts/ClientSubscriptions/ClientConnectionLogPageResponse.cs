namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>One page of the caller's own connection log.</summary>
    public sealed record ClientConnectionLogPageResponse
    {
        /// <summary>The connections this page holds, in the requested order.</summary>
        public required IReadOnlyList<ClientConnectionLogItemResponse> Items { get; init; }

        /// <summary>How many connections the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many connections one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
