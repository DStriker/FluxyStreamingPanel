using Fluxy.Core.Authentication.ReadModels;
using Fluxy.Core.Users.Commands;
using Fluxy.Core.Users.Enums;
using Fluxy.Core.Users.Models;
using Fluxy.Core.Users.ReadModels;
using Fluxy.Core.Users.Rows;

namespace Fluxy.Core.Users.Repositories
{
    /// <summary>
    /// Reads and writes the account rows and their groups.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The repository speaks models of this layer, never entities: a caller receives a
    /// <see cref="User"/> or an <see cref="AccountStanding"/> and never has to know that a row
    /// has a group navigation, a change tracker or a database representation at all.
    /// </para>
    /// <para>
    /// Reads that feed a decision return exactly the values the decision needs. The projection
    /// of <see cref="GetStandingAsync"/> is the clearest case: the authorization path must not
    /// fetch a password hash it will never compare, and the repository is the place that
    /// guarantees it does not.
    /// </para>
    /// </remarks>
    public interface IUserRepository
    {
        /// <summary>
        /// Finds the account with the given login name, with its group, or null when no row
        /// carries it.
        /// </summary>
        /// <param name="username">Login name, compared case sensitively.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<User?> FindByUsernameAsync(
            string username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Finds the account with the given identifier, with its group, or null when no row
        /// carries it.
        /// </summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<User?> FindByIdAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the current state, role and permissions of an account in one query.
        /// </summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The standing, with a null <see cref="AccountStanding.Status"/> when no row carries the
        /// identifier.
        /// </returns>
        Task<AccountStanding> GetStandingAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Whether the account's own row is <see cref="UserStatus.Registered"/>.
        /// </summary>
        /// <remarks>
        /// This is the gate the account-owned read endpoints apply before answering with
        /// anything about the account. It deliberately tests the row's own status, not the
        /// effective one: that is the question those endpoints have always asked, and changing
        /// it here would silently change who may read a session list.
        /// </remarks>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> IsRegisteredAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Whether any account exists in a group at the administrator level.
        /// </summary>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> HasAdminAsync(CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the level an account holds through its group, or null when no row carries the
        /// identifier.
        /// </summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<UserRole?> GetRoleAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the profile page's fields and the permissions the account's group grants.
        /// </summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<StoredProfile?> GetProfileAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Finds an account for a change, with its group and both halves of its status.
        /// </summary>
        /// <remarks>
        /// The row is read tracked so the intent methods that follow can stage their writes
        /// without reading it a second time. The model is still immutable: tracking is an
        /// implementation detail the caller cannot observe.
        /// </remarks>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<EditableAccount?> FindEditableByIdAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Finds an account by its email address for a confirmation, with its group.
        /// </summary>
        /// <param name="email">Email address, compared case sensitively.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<EditableAccount?> FindEditableByEmailAsync(
            string email,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Finds the account with the given login name for a registration request.
        /// </summary>
        /// <param name="username">Login name, compared case sensitively.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<StoredAccount?> FindForRegistrationByUsernameAsync(
            string username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Finds the account with the given email address for a registration request.
        /// </summary>
        /// <param name="email">Email address, compared case sensitively.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<StoredAccount?> FindForRegistrationByEmailAsync(
            string email,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Finds the account with the given login name for the public password reset flow.
        /// </summary>
        /// <param name="username">Login name, compared case sensitively.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<StoredAccount?> FindForPasswordResetAsync(
            string username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Whether an account other than <paramref name="exceptUserId"/> already holds the name.
        /// </summary>
        /// <param name="username">Login name, compared case sensitively.</param>
        /// <param name="exceptUserId">Account to compare against itself, or null for a create.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> IsUsernameTakenAsync(
            string username,
            Guid? exceptUserId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Whether an account other than <paramref name="exceptUserId"/> already holds the
        /// address.
        /// </summary>
        /// <param name="email">Email address, compared case sensitively.</param>
        /// <param name="exceptUserId">Account to compare against itself, or null for a create.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<bool> IsEmailTakenAsync(
            string email,
            Guid? exceptUserId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages a new account row for the next save.
        /// </summary>
        /// <param name="account">Values the row is written with.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>Identifier the new row carries.</returns>
        Task<Guid> AddAsync(
            NewAccount account,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages the password and the fresh code of an unfinished registration.
        /// </summary>
        /// <remarks>
        /// The row is expected to have been read by <see cref="FindForRegistrationByUsernameAsync"/>
        /// or <see cref="FindForRegistrationByEmailAsync"/> in the same request. When it is no
        /// longer tracked, the repository reads it again rather than guessing.
        /// </remarks>
        /// <param name="userId">Account whose registration is being replaced.</param>
        /// <param name="passwordHash">BCrypt hash of the new password.</param>
        /// <param name="codeHash">BCrypt hash of the new confirmation code.</param>
        /// <param name="expiresAt">Moment the new code stops being accepted.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task UpdatePendingRegistrationAsync(
            Guid userId,
            string passwordHash,
            string codeHash,
            DateTimeOffset expiresAt,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages the transition of an account from <see cref="UserStatus.Unregistered"/> to
        /// <see cref="UserStatus.Registered"/> and spends its registration code.
        /// </summary>
        /// <param name="userId">Account being confirmed.</param>
        /// <param name="registeredAt">Moment the account left Unregistered.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task ConfirmRegistrationAsync(
            Guid userId,
            DateTimeOffset registeredAt,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages a new login name on the account's row.
        /// </summary>
        /// <param name="userId">Account being changed.</param>
        /// <param name="username">Name the row must carry.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetUsernameAsync(
            Guid userId,
            string username,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages a new email address on the account's row.
        /// </summary>
        /// <param name="userId">Account being changed.</param>
        /// <param name="email">Address the row must carry.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetEmailAsync(
            Guid userId,
            string email,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages a new credit balance on the account's row.
        /// </summary>
        /// <remarks>
        /// The repository writes the value it is given; whether the value is non-negative, and
        /// whether a reseller is the only role that may hold a non-zero one, are rules of the
        /// service and are checked there before this is called.
        /// </remarks>
        /// <param name="userId">Account being changed.</param>
        /// <param name="credits">Balance the row must carry.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetCreditsAsync(
            Guid userId,
            int credits,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Subtracts <paramref name="amount"/> from the account's balance, but only while the
        /// balance still covers it, and reports how many rows changed.
        /// </summary>
        /// <param name="userId">Account whose balance is spent.</param>
        /// <param name="amount">Credits to subtract; zero or more.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The number of rows the statement matched: one when the balance covered the amount and
        /// zero when it did not (or the account does not exist).
        /// </returns>
        /// <remarks>
        /// <para>
        /// <b>The predicate is what makes the spend race-safe.</b> There is no version column and
        /// no concurrency token on <c>users</c>, so a read-then-write would let two parallel
        /// requests each see a balance of one and each write zero - an overdraw. The
        /// <c>credits &gt;= amount</c> in the <c>WHERE</c> is decided by the database, and the
        /// affected-row count is the verdict.
        /// </para>
        /// <para>
        /// <b>It is immediate and outside the unit of work.</b> <c>ExecuteUpdateAsync</c> runs as
        /// its own statement and is not rolled back by <c>SaveChangesAsync</c>, so the caller must
        /// run it inside <see cref="IUnitOfWork.ExecuteInTransactionAsync{T}"/> together with the
        /// subscription write and the log row - otherwise a failed insert keeps the money and
        /// loses the subscription.
        /// </para>
        /// </remarks>
        Task<int> TryDecrementCreditsAsync(
            Guid userId,
            int amount,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages a new password hash on the account's row.
        /// </summary>
        /// <param name="userId">Account being changed.</param>
        /// <param name="passwordHash">BCrypt hash the row must carry.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetPasswordHashAsync(
            Guid userId,
            string passwordHash,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages a display time zone on the account's row; null clears the preference.
        /// </summary>
        /// <param name="userId">Account being changed.</param>
        /// <param name="timeZone">Canonical IANA identifier, or null for the browser default.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetTimeZoneAsync(
            Guid userId,
            string? timeZone,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages a move of the account into another group.
        /// </summary>
        /// <param name="userId">Account being changed.</param>
        /// <param name="groupId">Group the row must join.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetGroupAsync(
            Guid userId,
            Guid groupId,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages the account's own status and the registration stamp that goes with it.
        /// </summary>
        /// <param name="userId">Account being changed.</param>
        /// <param name="status">State the row must carry.</param>
        /// <param name="registeredAt">Stamp the row must carry, or null to clear it.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetStatusAsync(
            Guid userId,
            UserStatus status,
            DateTimeOffset? registeredAt,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Stages the two switches of the account's login guard.
        /// </summary>
        /// <param name="userId">Account being changed.</param>
        /// <param name="geoProtectionEnabled">Whether an unlisted network is refused.</param>
        /// <param name="bindSessionToIp">Whether a session is bound to its opening address.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task SetLoginGuardSwitchesAsync(
            Guid userId,
            bool geoProtectionEnabled,
            bool bindSessionToIp,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one filtered page of the admin account list.</summary>
        /// <param name="page">One-based page wanted.</param>
        /// <param name="pageSize">How many accounts one page holds.</param>
        /// <param name="search">Case-insensitive substring of username or email, or null.</param>
        /// <param name="groupId">Group to keep, or null for every group.</param>
        /// <param name="status">Effective state to keep, or null for every state.</param>
        /// <param name="sortBy">Column to order by.</param>
        /// <param name="sortOrder">Which way to run.</param>
        /// <param name="visibleRoles">Roles the caller may see.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<AdminUserPage> GetAdminPageAsync(
            int page,
            int pageSize,
            string? search,
            Guid? groupId,
            UserStatus? status,
            AdminUserSortField sortBy,
            AdminUserSortOrder sortOrder,
            IReadOnlyCollection<UserRole> visibleRoles,
            CancellationToken cancellationToken = default);

        /// <summary>
        /// Reads the current values one admin write flow needs, including the group's state.
        /// </summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<AdminAccount?> GetAdminAccountAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>Reads one account in full for the admin edit form.</summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task<AdminUserDetail?> GetAdminDetailAsync(
            Guid userId,
            CancellationToken cancellationToken = default);

        /// <summary>Stages the removal of an account read for update.</summary>
        /// <param name="userId">Identifier of the account.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        Task RemoveAsync(
            Guid userId,
            CancellationToken cancellationToken = default);
    }
}
