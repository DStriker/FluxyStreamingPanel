namespace Fluxy.API.Contracts.ResellerLogs
{
    /// <summary>
    /// One row of the reseller's own credit log: the change and the sentence that describes it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The amount is a signed delta.</b> Positive is credit issued, negative is credit spent,
    /// and zero is the entry an account created with no initial credit carries.
    /// </para>
    /// <para>
    /// <b>The identifiers of the ledger's two accounts are deliberately absent.</b> The row is
    /// always read for the subject of the presented token, so the reseller identifier would only
    /// repeat the caller's own identity, and the issuing administrator is an operator the reseller
    /// panel has no other way to name. The remaining fields are the change itself.
    /// </para>
    /// </remarks>
    public sealed record ResellerCreditLogItemResponse
    {
        /// <summary>Identifier of the ledger entry, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Signed change to the balance: positive issued, negative spent.</summary>
        public required int Amount { get; init; }

        /// <summary>English sentence describing the change.</summary>
        public required string Description { get; init; }

        /// <summary>When the entry was written.</summary>
        public required DateTimeOffset CreatedAt { get; init; }
    }
}
