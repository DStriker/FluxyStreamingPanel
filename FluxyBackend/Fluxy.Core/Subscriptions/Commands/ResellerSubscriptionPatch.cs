namespace Fluxy.Core.Subscriptions.Commands
{
    /// <summary>
    /// What a reseller changes about one of its own subscriptions: exactly the fields a plan does
    /// not own.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The allowlist is the type. There is deliberately no <c>TariffPlanId</c>, no
    /// <c>ExpireAt</c>, no connection ceiling, no formats, no bouquet set, no lock flag and no
    /// issuer: those are the plan's to derive, and a command that cannot carry them cannot
    /// write them. The transport refuses a body that names one by its camelCase name before
    /// this command is built.
    /// </para>
    /// <para>
    /// A nullable text field answers "keep" and "clear" without a second field: <c>null</c>
    /// keeps whatever the row holds, an empty string clears it, and anything else is the new
    /// value. The two lists follow the same rule every other list on this API follows.
    /// </para>
    /// </remarks>
    public sealed record ResellerSubscriptionPatch
    {
        /// <summary>New playlist id, empty to clear, null to keep.</summary>
        public string? PlaylistId { get; init; }

        /// <summary>New MAG MAC, empty to clear, null to keep.</summary>
        public string? MagMac { get; init; }

        /// <summary>New Enigma2 MAC, empty to clear, null to keep.</summary>
        public string? Enigma2Mac { get; init; }

        /// <summary>New addresses, empty to clear, null to keep.</summary>
        public IReadOnlyList<string>? IpWhitelist { get; init; }

        /// <summary>New user agents, empty to clear, null to keep.</summary>
        public IReadOnlyList<string>? UserAgentWhitelist { get; init; }

        /// <summary>The preferred server to attach, or null to leave the reference alone.</summary>
        public Guid? PreferredServerId { get; init; }

        /// <summary>
        /// True to null the preferred-server reference. Ignored when
        /// <see cref="PreferredServerId"/> names a server.
        /// </summary>
        public bool ClearPreferredServer { get; init; }
    }
}
