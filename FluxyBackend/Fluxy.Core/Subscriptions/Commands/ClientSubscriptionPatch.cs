namespace Fluxy.Core.Subscriptions.Commands
{
    /// <summary>
    /// The eight fields a client may change on one of its own subscriptions.
    /// </summary>
    /// <remarks>
    /// A null identifier means "keep": a null playlist/MAC leaves it untouched, and an empty
    /// value is refused because a client may replace an existing identifier but may not clear
    /// one. The two lists follow the API's list rule: null keeps, an empty list clears, a
    /// non-empty list replaces. A preferred server is set by identifier or cleared by its flag;
    /// sending both is refused. The provider lock is a strict boolean and is independent of any
    /// plan. The transport refuses every other body field by its canonical camelCase name before
    /// this command is built.
    /// </remarks>
    public sealed record ClientSubscriptionPatch
    {
        /// <summary>Replacement playlist id, or null to keep.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>Replacement MAG MAC, or null to keep.</summary>
        public string? MagMac { get; init; }

        /// <summary>Replacement Enigma2 MAC, or null to keep.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>Replacement IP/CIDR allowlist, empty to clear, null to keep.</summary>
        public IReadOnlyList<string>? IpWhitelist { get; init; }

        /// <summary>Replacement user-agent allowlist, empty to clear, null to keep.</summary>
        public IReadOnlyList<string>? UserAgentWhitelist { get; init; }

        /// <summary>The preferred server to attach, or null to leave the reference alone.</summary>
        public Guid? PreferredServerId { get; init; }

        /// <summary>
        /// True to null the preferred-server reference. Sending it together with
        /// <see cref="PreferredServerId"/> is refused by the client service.
        /// </summary>
        public bool ClearPreferredServer { get; init; }

        /// <summary>New provider-lock flag, or null to keep the current one.</summary>
        public bool? IsIspLock { get; init; }
    }
}
