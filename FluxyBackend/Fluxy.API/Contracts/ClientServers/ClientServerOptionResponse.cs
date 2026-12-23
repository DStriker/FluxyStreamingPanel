namespace Fluxy.API.Contracts.ClientServers
{
    /// <summary>
    /// One entry of the client's preferred-server picker: the identifier and the name it is
    /// chosen by, and nothing else.
    /// </summary>
    /// <remarks>
    /// The client Select needs only these two safe fields. Latency, addresses, ports, status,
    /// credentials, internal flags and the timeshift-only flag used by admin/stream forms stay
    /// out of the client contract. The endpoint is gated by the Client role alone and reads the
    /// same ordered picker rows as the reseller/admin subscription forms.
    /// </remarks>
    public sealed record ClientServerOptionResponse
    {
        /// <summary>Identifier of the server, as text.</summary>
        public required string Id { get; init; }

        /// <summary>Display name.</summary>
        public required string Name { get; init; }
    }
}
