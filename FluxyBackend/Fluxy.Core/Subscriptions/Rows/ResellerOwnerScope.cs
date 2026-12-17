namespace Fluxy.Core.Subscriptions.Rows
{
    /// <summary>
    /// The group whose sellable plans a reseller read should answer, resolved from the optional
    /// owner the query named.
    /// </summary>
    /// <remarks>
    /// <para>
    /// With no owner named, the scope is the caller's own group. With one named, it is the
    /// resolved owner's group - and only this reseller or a <c>Client</c> resolves, exactly as
    /// the subscription owner rule states.
    /// </para>
    /// <para>
    /// A miss is <see cref="Found"/> false with a null group, which the transport answers as
    /// <c>404 owner_not_found</c>. It carries no identifier, so an unresolvable owner is the
    /// same answer whatever it was.
    /// </para>
    /// </remarks>
    public sealed record ResellerOwnerScope
    {
        /// <summary>Whether the named owner (or the caller, when none was named) was resolved.</summary>
        public required bool Found { get; init; }

        /// <summary>Group whose plans are available to that owner, when it was resolved.</summary>
        public Guid? GroupId { get; init; }
    }
}
