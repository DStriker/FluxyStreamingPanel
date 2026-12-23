namespace Fluxy.API.Contracts.ClientContent
{
    /// <summary>One page of the active series catalogue.</summary>
    public sealed record ClientSeriesPageResponse
    {
        /// <summary>The series this page holds, in the requested order.</summary>
        public required IReadOnlyList<ClientSeriesItemResponse> Items { get; init; }

        /// <summary>How many series the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many series one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
