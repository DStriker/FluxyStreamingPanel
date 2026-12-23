namespace Fluxy.API.Contracts.ClientSubscriptions
{
    /// <summary>One page of the tariff plans available to the caller's group.</summary>
    public sealed record ClientTariffPlanPageResponse
    {
        /// <summary>The plans this page holds, in the requested order.</summary>
        public required IReadOnlyList<ClientTariffPlanItemResponse> Items { get; init; }

        /// <summary>How many plans the same filter admits, all pages together.</summary>
        public required int Total { get; init; }

        /// <summary>One-based page this answer is.</summary>
        public required int Page { get; init; }

        /// <summary>How many plans one page holds.</summary>
        public required int PageSize { get; init; }
    }
}
