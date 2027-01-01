namespace Fluxy.Core.Portal.Outcomes
{
    /// <summary>
    /// The answer of one portal request before the controller maps it to HTTP.
    /// </summary>
    public sealed record PortalResponse
    {
        /// <summary>Which wire shape the controller answers with.</summary>
        public required Enums.PortalResponseKind Kind { get; init; }

        /// <summary>Complete JSON body for <see cref="Enums.PortalResponseKind.Json"/>, else null.</summary>
        public string? Json { get; init; }
    }
}
