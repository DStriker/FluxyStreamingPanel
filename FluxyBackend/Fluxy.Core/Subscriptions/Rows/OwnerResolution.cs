using Fluxy.Core.Users.Enums;

namespace Fluxy.Core.Subscriptions.Rows
{
    /// <summary>
    /// The answer to "may this reseller issue a subscription to that account": found for the
    /// caller itself or a <c>Client</c>, and not found for everything else.
    /// </summary>
    /// <remarks>
    /// <b>A miss carries nothing.</b> An administrator, another reseller and a username no
    /// account holds all answer the same <see cref="Found"/> false with every other property
    /// null, so the lookup is not an existence oracle for accounts the caller may not sell to.
    /// </remarks>
    public sealed record OwnerResolution
    {
        /// <summary>Whether the account may be the owner of a subscription this reseller issues.</summary>
        public required bool Found { get; init; }

        /// <summary>Identifier of the account, when it was found.</summary>
        public Guid? Id { get; init; }

        /// <summary>Login name of the account, when it was found.</summary>
        public string? Username { get; init; }

        /// <summary>Level the account holds, when it was found.</summary>
        public UserRole? Role { get; init; }
    }
}
