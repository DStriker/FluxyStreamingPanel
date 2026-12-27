namespace Fluxy.API.Contracts.Epg
{
    /// <summary>
    /// One guide source that failed at fetch, parse or persistence during a manual reload.
    /// </summary>
    /// <remarks>
    /// Safe fields only: the source identifier, its stored display name and the stable failure
    /// category code. The URL, the raw guide, exception text, the target's resolved address and
    /// HTTP details are deliberately absent. A prune failure is not reported here - it is
    /// logged only and leaves the source's guide data untouched.
    /// </remarks>
    public sealed record AdminEpgReloadFailureResponse
    {
        /// <summary>Identifier of the source, as its UUID string.</summary>
        public required string Id { get; init; }

        /// <summary>Display name the source is stored under.</summary>
        public required string Name { get; init; }

        /// <summary>Stable <c>epg_refresh_*</c> failure category code.</summary>
        public required string Code { get; init; }
    }
}
