namespace Fluxy.Core.Subscriptions.Enums
{
    /// <summary>
    /// What a client sent for one service identifier: absent/null keeps, blank is refused, and
    /// anything else proposes a replacement.
    /// </summary>
    public enum ClientIdentifierPatchKind
    {
        /// <summary>The field was null or absent, so the stored value is kept.</summary>
        Keep,

        /// <summary>A blank value was sent; identifiers may be replaced but never cleared.</summary>
        RefuseEmpty,

        /// <summary>A non-blank replacement was sent.</summary>
        Replace
    }
}
