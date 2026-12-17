using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Core.Persistence.Exceptions;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Servers.Repositories;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.Models;
using Fluxy.Core.Subscriptions.Outcomes;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Rows;
using Fluxy.Core.Users.Commands;
using Fluxy.Core.Users.Models;
using Fluxy.Core.Users.Repositories;
using Fluxy.Core.Users.Utils;

namespace Fluxy.Application.Subscriptions.Services
{
    /// <summary>
    /// Reads and changes the subscriptions one reseller issued, spending that reseller's own
    /// credits where a plan charges.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One ownership gate, and no verb reaches a row any other way.</b>
    /// <see cref="RequireOwnedAsync"/> is the only read that can hand a row to a write: it answers
    /// the detail when the row's issuer is the subject, and null for a row that does not exist
    /// <i>and</i> for one that belongs to another reseller. The two are the same answer by design,
    /// so the endpoint is not an oracle for another reseller's rows, and a verb added later
    /// inherits the fence instead of re-deriving it.
    /// </para>
    /// <para>
    /// <b>The plan is the source of truth for what it owns.</b> A create is mandatory under a plan
    /// and derives the expiry, the connection ceiling, the formats, the bouquet set, the locks, the
    /// trial and restream flags and the issuer from it; the reseller patch cannot name any of
    /// them. Those are facts about the subscription, so they are derived with
    /// <see cref="SubscriptionRules"/> rather than restated here.
    /// </para>
    /// <para>
    /// <b>Credits are spent atomically.</b> A charged create or prolong runs the conditional
    /// decrement, the row write and the one ledger line inside one transaction; a failed insert
    /// rolls the decrement back, so the money is never kept without the subscription. Zero-cost
    /// plans charge nothing and write no ledger row.
    /// </para>
    /// </remarks>
    public sealed class ResellerSubscriptionService : IResellerSubscriptionService
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IUserRepository _users;
        private readonly ICreditLogRepository _creditLogs;
        private readonly IServerRepository _servers;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ISettingsSnapshotProvider _settings;
        private readonly ISubscriptionService _generator;
        private readonly TimeProvider _time;

        /// <summary>
        /// Initializes a new instance of the <see cref="ResellerSubscriptionService"/> class.
        /// </summary>
        /// <param name="subscriptions">Repository holding the subscription rows.</param>
        /// <param name="users">Repository the owner and the balance are read from.</param>
        /// <param name="creditLogs">Repository the spend's ledger line is staged in.</param>
        /// <param name="servers">Repository that answers whether a named server exists.</param>
        /// <param name="unitOfWork">Commits one operation and owns its transaction.</param>
        /// <param name="settings">Stored settings the trial switch is read from.</param>
        /// <param name="generator">Service whose playlist mint the generator route delegates to.</param>
        /// <param name="time">Clock the expiry arithmetic is measured from.</param>
        public ResellerSubscriptionService(
            ISubscriptionRepository subscriptions,
            IUserRepository users,
            ICreditLogRepository creditLogs,
            IServerRepository servers,
            IUnitOfWork unitOfWork,
            ISettingsSnapshotProvider settings,
            ISubscriptionService generator,
            TimeProvider time)
        {
            _subscriptions = subscriptions;
            _users = users;
            _creditLogs = creditLogs;
            _servers = servers;
            _unitOfWork = unitOfWork;
            _settings = settings;
            _generator = generator;
            _time = time;
        }

        /// <inheritdoc />
        public Task<SubscriptionPage> GetPageAsync(
            Guid resellerId,
            int page,
            int pageSize,
            string? search,
            Guid? ownerId,
            SubscriptionStatus? status,
            SubscriptionSortField sortBy,
            SubscriptionSortOrder sortOrder,
            CancellationToken cancellationToken = default)
            // The issuer is forced, never read from the request: the subject is the only scope
            // this list has, and an owner filter can only narrow further, never widen.
            => _subscriptions.GetPageAsync(
                page,
                pageSize,
                search,
                ownerId,
                resellerId,
                status,
                sortBy,
                sortOrder,
                cancellationToken);

        /// <inheritdoc />
        public Task<SubscriptionDetail?> GetAsync(
            Guid resellerId,
            Guid id,
            CancellationToken cancellationToken = default)
            => RequireOwnedAsync(resellerId, id, cancellationToken);

        /// <inheritdoc />
        public Task<IReadOnlyList<SubscriptionOwnerRow>> GetOwnersAsync(
            Guid resellerId,
            CancellationToken cancellationToken = default)
            => _subscriptions.ReadOwnersAsync(resellerId, cancellationToken);

        /// <inheritdoc />
        public async Task<OwnerResolution> LookupOwnerAsync(
            Guid resellerId,
            string? username,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(username))
            {
                return new OwnerResolution { Found = false };
            }

            var account = await _users.FindByUsernameAsync(username.Trim(), cancellationToken);

            return ResellerSubscriptionRules.ResolveOwner(resellerId, account);
        }

        /// <inheritdoc />
        public async Task<ResellerOwnerScope> ResolveOwnerScopeAsync(
            Guid resellerId,
            Guid? ownerId,
            CancellationToken cancellationToken = default)
        {
            // A read with no owner named is a read for the caller itself. Either way the scope is
            // a group whose plans are sellable to that account, and only self or a Client resolves.
            var account = ownerId is { } wanted
                ? await _users.FindByIdAsync(wanted, cancellationToken)
                : await _users.FindByIdAsync(resellerId, cancellationToken);

            if (account is null
                || !ResellerSubscriptionRules.CanBeOwnedBy(resellerId, account.Id, account.Role))
            {
                return new ResellerOwnerScope { Found = false };
            }

            return new ResellerOwnerScope { Found = true, GroupId = account.GroupId };
        }

        /// <inheritdoc />
        public async Task<ResellerSubscriptionOutcome> CreateAsync(
            Guid resellerId,
            NewResellerSubscription input,
            CancellationToken cancellationToken = default)
        {
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            // The owner is resolved by username and the rule is the role: self or a Client. This
            // is the authoritative check; the lookup endpoint only drives the form's state.
            var ownerResolution = await LookupOwnerAsync(
                resellerId,
                input.OwnerUsername,
                cancellationToken);

            if (!ownerResolution.Found)
            {
                errors[nameof(NewResellerSubscription.OwnerUsername)] =
                    ResellerSubscriptionRules.OwnerNotFoundRule;
            }

            var owner = ownerResolution.Found
                ? await _subscriptions.GetOwnerContextAsync(
                    ownerResolution.Id!.Value,
                    cancellationToken)
                : null;

            if (ownerResolution.Found && owner is null)
            {
                errors[nameof(NewResellerSubscription.OwnerUsername)] =
                    ResellerSubscriptionRules.OwnerNotFoundRule;
            }

            // A plan is mandatory: the reseller form has no plan-less branch, and a subscription
            // without a plan would have no duration to prolong by and no price to charge.
            var plan = await ResolvePlanAsync(
                input.TariffPlanId,
                owner,
                errors,
                cancellationToken);

            if (input.PreferredServerId is { } preferredServerId
                && await _servers.GetReferenceAsync(preferredServerId, cancellationToken) is null)
            {
                errors[nameof(NewResellerSubscription.PreferredServerId)] =
                    SubscriptionRules.PreferredServerNotFoundRule;
            }

            var now = _time.GetUtcNow();

            var derived = plan is null
                ? null
                : SubscriptionRules.Derive(plan, SubscriptionRules.ExpiryOf(now, plan));

            var playlistId = SubscriptionRules.ReadPlaylistId(input.PlaylistId, errors);
            var magMac = SubscriptionRules.ReadMac(
                input.MagMac,
                nameof(NewResellerSubscription.MagMac),
                errors);
            var enigma2Mac = SubscriptionRules.ReadMac(
                input.Enigma2Mac,
                nameof(NewResellerSubscription.Enigma2Mac),
                errors);

            var (ipWhitelist, ipErrors) = SubscriptionRules.NormalizeIpWhitelist(input.IpWhitelist);
            var (userAgents, userAgentErrors) =
                SubscriptionRules.NormalizeUserAgentWhitelist(input.UserAgentWhitelist);

            Merge(ipErrors, errors);
            Merge(userAgentErrors, errors);

            if (errors.Count > 0 || owner is null || plan is null)
            {
                return Invalid(errors);
            }

            // What the plan owns is derived, and the services it cannot deliver are cleared before
            // the uniqueness probe so a value about to be dropped is not refused as a duplicate.
            var effective = new Subscription
            {
                Id = Guid.Empty,
                UserId = owner.Id,
                PlaylistId = playlistId,
                ExpireAt = derived!.ExpireAt,
                TariffPlanId = plan.Id,
                PreferredServerId = input.PreferredServerId,
                MaxConnections = derived.MaxConnections,
                IsRestreamer = derived.IsRestreamer,
                IpWhitelist = ipWhitelist,
                UserAgentWhitelist = userAgents,

                // Not settable by a reseller: the plan does not own the provider lock, so it is
                // the default rather than a field of the request.
                IsIspLock = false,
                IsCountryLock = derived.IsCountryLock,
                IsTrial = derived.IsTrial,
                ResellerId = resellerId,
                OutputFormats = derived.OutputFormats,
                MagMac = magMac,
                IsStbLock = derived.IsStbLock,
                Enigma2Mac = enigma2Mac,
                BouquetIds = [],
                CreatedAt = now,
                UpdatedAt = now
            };

            if (effective.IsTrial && !_settings.ApplicationSnapshot.EnableTrials)
            {
                errors[nameof(Subscription.IsTrial)] = SubscriptionRules.TrialsDisabledRule;
            }

            var services = ApplyServiceSupport(effective, derived);

            if (services is null)
            {
                AddServiceRequiredError(errors);
            }

            var duplicate = await FindDuplicateAsync(
                services?.PlaylistId,
                services?.MagMac,
                services?.Enigma2Mac,
                exceptSubscription: null,
                cancellationToken);

            if (duplicate is { } duplicatedField)
            {
                return AlreadyExists(duplicatedField);
            }

            if (errors.Count > 0)
            {
                return Invalid(errors);
            }

            var cost = plan.Cost;

            var newSubscription = new NewSubscription
            {
                UserId = owner.Id,
                ResellerId = resellerId,
                PlaylistId = services!.PlaylistId,
                ExpireAt = services.ExpireAt,
                TariffPlanId = plan.Id,
                PreferredServerId = services.PreferredServerId,
                MaxConnections = services.MaxConnections,
                IsRestreamer = services.IsRestreamer,
                IpWhitelist = services.IpWhitelist,
                UserAgentWhitelist = services.UserAgentWhitelist,
                IsIspLock = services.IsIspLock,
                IsCountryLock = services.IsCountryLock,
                IsTrial = services.IsTrial,
                OutputFormats = services.OutputFormats,
                MagMac = services.MagMac,
                IsStbLock = services.IsStbLock,
                Enigma2Mac = services.Enigma2Mac,
                BouquetIds = []
            };

            var description = CreditLogDescriptions.SubscriptionIssued(
                plan.Name,
                cost,
                owner.Username);

            return await ChargeAndWriteAsync(
                resellerId,
                cost,
                description,
                async ct =>
                {
                    var subscriptionId = await _subscriptions.AddAsync(
                        newSubscription,
                        [],
                        ct);

                    return new ResellerSubscriptionOutcome
                    {
                        Action = ResellerSubscriptionAction.Created,
                        SubscriptionId = subscriptionId,
                        Cost = cost
                    };
                },
                cancellationToken,
                onViolation: violation => MapViolation(violation));
        }

        /// <inheritdoc />
        public async Task<ResellerSubscriptionOutcome> UpdateAsync(
            Guid resellerId,
            Guid id,
            ResellerSubscriptionPatch patch,
            CancellationToken cancellationToken = default)
        {
            // Ownership first: a foreign row answers not found before any field is judged, and no
            // field of it is written.
            var detail = await RequireOwnedAsync(resellerId, id, cancellationToken);

            if (detail is null)
            {
                return NotFound(id);
            }

            var current = await _subscriptions.FindForUpdateAsync(id, cancellationToken);

            if (current is null)
            {
                return NotFound(id);
            }

            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            var playlistId = patch.PlaylistId is null
                ? current.PlaylistId
                : SubscriptionRules.ReadPlaylistId(patch.PlaylistId, errors);

            var magMac = patch.MagMac is null
                ? current.MagMac
                : SubscriptionRules.ReadMac(patch.MagMac, "MagMac", errors);

            var enigma2Mac = patch.Enigma2Mac is null
                ? current.Enigma2Mac
                : SubscriptionRules.ReadMac(patch.Enigma2Mac, "Enigma2Mac", errors);

            var ipWhitelist = current.IpWhitelist;

            if (patch.IpWhitelist is not null)
            {
                var (value, ipErrors) = SubscriptionRules.NormalizeIpWhitelist(patch.IpWhitelist);
                ipWhitelist = value;
                Merge(ipErrors, errors);
            }

            var userAgents = current.UserAgentWhitelist;

            if (patch.UserAgentWhitelist is not null)
            {
                var (value, agentErrors) =
                    SubscriptionRules.NormalizeUserAgentWhitelist(patch.UserAgentWhitelist);
                userAgents = value;
                Merge(agentErrors, errors);
            }

            var preferredServerId = await ResolvePreferredServerAsync(
                patch,
                current,
                errors,
                cancellationToken);

            // Only the fields a plan does not own move; every plan-owned value is passed through
            // from the stored row, because this command cannot name one.
            var effective = current with
            {
                PlaylistId = playlistId,
                MagMac = magMac,
                Enigma2Mac = enigma2Mac,
                IpWhitelist = ipWhitelist,
                UserAgentWhitelist = userAgents,
                PreferredServerId = preferredServerId
            };

            var services = ApplyServiceSupport(effective, detail.Derived);

            if (services is null)
            {
                AddServiceRequiredError(errors);
            }

            var duplicate = await FindDuplicateAsync(
                services?.PlaylistId,
                services?.MagMac,
                services?.Enigma2Mac,
                id,
                cancellationToken);

            if (duplicate is { } duplicatedField)
            {
                return AlreadyExists(duplicatedField, id);
            }

            if (errors.Count > 0)
            {
                return Invalid(errors, id);
            }

            if (await _subscriptions.UpdateAsync(id, services!, cancellationToken) is false)
            {
                return NotFound(id);
            }

            try
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (UniqueViolationException violation)
            {
                return MapViolation(violation, id);
            }

            return new ResellerSubscriptionOutcome
            {
                Action = ResellerSubscriptionAction.Updated,
                SubscriptionId = id
            };
        }

        /// <inheritdoc />
        public async Task<ResellerSubscriptionOutcome> ProlongAsync(
            Guid resellerId,
            Guid id,
            CancellationToken cancellationToken = default)
        {
            var detail = await RequireOwnedAsync(resellerId, id, cancellationToken);

            if (detail is null)
            {
                return NotFound(id);
            }

            if (detail.TariffPlanId is not { } planId)
            {
                return Invalid(
                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        ["TariffPlanId"] = SubscriptionRules.ProlongRequiresPlanRule
                    },
                    id);
            }

            var plan = await _subscriptions.GetPlanContextAsync(planId, cancellationToken);

            if (plan is null)
            {
                return Invalid(
                    new Dictionary<string, string[]>(StringComparer.Ordinal)
                    {
                        ["TariffPlanId"] = SubscriptionRules.PlanNotFoundRule
                    },
                    id);
            }

            var cost = plan.Cost;
            var description = CreditLogDescriptions.SubscriptionProlonged(
                plan.Name,
                cost,
                detail.Username);

            return await ChargeAndWriteAsync(
                resellerId,
                cost,
                description,
                async ct =>
                {
                    // The row is re-read inside the transaction. A read taken before it would let
                    // two charged prolongations compute the next expiry from the same stored value;
                    // because the conditional decrement above takes the balance row's lock, the
                    // second caller's read here runs after the first commit and sees the expiry it
                    // wrote, so each charge buys exactly one extension.
                    var current = await _subscriptions.FindForUpdateAsync(id, ct);

                    if (current is null)
                    {
                        return NotFound(id);
                    }

                    var now = _time.GetUtcNow();

                    var prolonged = current with
                    {
                        ExpireAt = SubscriptionRules.ProlongedExpiry(now, current.ExpireAt, plan),
                        UpdatedAt = now
                    };

                    if (await _subscriptions.UpdateAsync(id, prolonged, ct) is false)
                    {
                        return NotFound(id);
                    }

                    return new ResellerSubscriptionOutcome
                    {
                        Action = ResellerSubscriptionAction.Prolonged,
                        SubscriptionId = id,
                        Cost = cost
                    };
                },
                cancellationToken,
                onViolation: violation => MapViolation(violation, id));
        }

        /// <inheritdoc />
        public Task<string> GeneratePlaylistIdAsync(CancellationToken cancellationToken = default)
            // The one generator of this installation: the reseller route delegates rather than
            // minting a second kind of identifier the table would have to accept.
            => _generator.GeneratePlaylistIdAsync(cancellationToken);

        /// <summary>
        /// The one ownership gate: a row is handed out only when its issuer is the subject.
        /// </summary>
        /// <param name="subject">Issuer the row must belong to - the token's subject.</param>
        /// <param name="id">Identifier of the subscription.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <returns>
        /// The detail for an owned row, or null for a row that does not exist and for one that
        /// belongs to another reseller - the two are deliberately indistinguishable.
        /// </returns>
        private async Task<SubscriptionDetail?> RequireOwnedAsync(
            Guid subject,
            Guid id,
            CancellationToken cancellationToken)
        {
            var detail = await _subscriptions.GetAsync(id, cancellationToken);

            return detail is not null && detail.ResellerId == subject ? detail : null;
        }

        /// <summary>
        /// Resolves the mandatory plan a create names, recording why it cannot be attached.
        /// </summary>
        private async Task<SubscriptionPlanContext?> ResolvePlanAsync(
            Guid? planId,
            SubscriptionOwnerContext? owner,
            Dictionary<string, string[]> errors,
            CancellationToken cancellationToken)
        {
            if (planId is not { } wanted)
            {
                errors["TariffPlanId"] = ResellerSubscriptionRules.PlanRequiredRule;
                return null;
            }

            var plan = await _subscriptions.GetPlanContextAsync(wanted, cancellationToken);

            if (plan is null)
            {
                errors["TariffPlanId"] = SubscriptionRules.PlanNotFoundRule;
                return null;
            }

            // The plan is only attachable while its groups include the group the resolved owner
            // belongs to. The owner check above may have failed, in which case there is no group to
            // compare against and the plan is not the reason to report.
            if (owner is not null
                && ResellerSubscriptionRules.IsPlanAvailable(plan, owner.GroupId) is false)
            {
                errors["TariffPlanId"] = SubscriptionRules.PlanUnavailableRule;
                return null;
            }

            return plan;
        }

        /// <summary>
        /// Resolves the preferred server a patch leaves the row with, recording one that names
        /// nothing.
        /// </summary>
        private async Task<Guid?> ResolvePreferredServerAsync(
            ResellerSubscriptionPatch patch,
            Subscription current,
            Dictionary<string, string[]> errors,
            CancellationToken cancellationToken)
        {
            if (patch.PreferredServerId is { } wanted)
            {
                if (await _servers.GetReferenceAsync(wanted, cancellationToken) is null)
                {
                    errors["PreferredServerId"] = SubscriptionRules.PreferredServerNotFoundRule;
                }

                return wanted;
            }

            if (patch.ClearPreferredServer)
            {
                return null;
            }

            return current.PreferredServerId;
        }

        /// <summary>
        /// Runs a charged write as one transaction: the conditional decrement, the row write and the
        /// ledger line commit together, or none of them does.
        /// </summary>
        /// <param name="resellerId">Issuer whose balance is spent - the token's subject.</param>
        /// <param name="cost">Credits the operation charges; zero skips the spend and the line.</param>
        /// <param name="description">Sentence the ledger line carries when one is written.</param>
        /// <param name="write">The row write the charge pays for.</param>
        /// <param name="cancellationToken">Token to cancel the operation.</param>
        /// <param name="onViolation">Maps a unique violation to an outcome for this operation.</param>
        private async Task<ResellerSubscriptionOutcome> ChargeAndWriteAsync(
            Guid resellerId,
            int cost,
            string description,
            Func<CancellationToken, Task<ResellerSubscriptionOutcome>> write,
            CancellationToken cancellationToken,
            Func<UniqueViolationException, ResellerSubscriptionOutcome> onViolation)
        {
            try
            {
                return await _unitOfWork.ExecuteInTransactionAsync(
                    async ct =>
                    {
                        // The predicate is what makes two parallel spends unable to overdraw; a
                        // zero-row answer means this operation cannot pay and nothing is staged.
                        if (cost > 0)
                        {
                            var affected = await _users.TryDecrementCreditsAsync(
                                resellerId,
                                cost,
                                ct);

                            if (affected == 0)
                            {
                                return InsufficientCredits();
                            }
                        }

                        var outcome = await write(ct);

                        // A charged write that did not land (the row vanished between the gate and
                        // the write) must not keep the money: the decrement is rolled back with the
                        // rest of the transaction. Zero-cost operations have nothing staged to roll
                        // back and answer their outcome directly.
                        if (cost > 0
                            && outcome.Action is not (
                                ResellerSubscriptionAction.Created
                                or ResellerSubscriptionAction.Prolonged))
                        {
                            throw new ChargeRollbackException(outcome);
                        }

                        if (cost > 0)
                        {
                            await _creditLogs.AddAsync(
                                new NewCreditLog
                                {
                                    ResellerId = resellerId,
                                    IssuedById = null,
                                    Amount = -cost,
                                    Description = description
                                },
                                ct);
                        }

                        await _unitOfWork.SaveChangesAsync(ct);

                        return outcome;
                    },
                    cancellationToken);
            }
            catch (ChargeRollbackException rollback)
            {
                return rollback.Outcome;
            }
            catch (UniqueViolationException violation)
            {
                return onViolation(violation);
            }
        }

        /// <summary>
        /// Clears the services the effective plan does not support, or reports that nothing would
        /// remain.
        /// </summary>
        private static Subscription? ApplyServiceSupport(
            Subscription row,
            SubscriptionDerived? derived)
            => ApplyServiceSupport(
                row,
                derived?.SupportsPlaylist,
                derived?.SupportsMag,
                derived?.SupportsEnigma2);

        /// <summary>
        /// Clears the services the effective plan does not support, or reports that nothing would
        /// remain, from the detail's plan-derived values.
        /// </summary>
        private static Subscription? ApplyServiceSupport(
            Subscription row,
            SubscriptionDerivedValues? derived)
            => ApplyServiceSupport(
                row,
                derived?.SupportsPlaylist,
                derived?.SupportsMag,
                derived?.SupportsEnigma2);

        private static Subscription? ApplyServiceSupport(
            Subscription row,
            bool? supportsPlaylist,
            bool? supportsMag,
            bool? supportsEnigma2)
        {
            var allowsPlaylist = supportsPlaylist ?? true;
            var allowsMag = supportsMag ?? true;
            var allowsEnigma2 = supportsEnigma2 ?? true;

            if (SubscriptionRules.LeavesNoService(
                row.PlaylistId,
                row.MagMac,
                row.Enigma2Mac,
                allowsPlaylist,
                allowsMag,
                allowsEnigma2))
            {
                return null;
            }

            return row with
            {
                PlaylistId = allowsPlaylist ? row.PlaylistId : null,
                MagMac = allowsMag ? row.MagMac : null,
                Enigma2Mac = allowsEnigma2 ? row.Enigma2Mac : null
            };
        }

        /// <summary>Records the minimum-one-service refusal under all three service fields.</summary>
        private static void AddServiceRequiredError(Dictionary<string, string[]> errors)
        {
            foreach (var field in new[] { "PlaylistId", "MagMac", "Enigma2Mac" })
            {
                errors[field] = SubscriptionRules.ServiceRequiredRule;
            }
        }

        /// <summary>Finds the first of the three uniqueness rules a save would break.</summary>
        private async Task<string?> FindDuplicateAsync(
            string? playlistId,
            string? magMac,
            string? enigma2Mac,
            Guid? exceptSubscription,
            CancellationToken cancellationToken)
        {
            if (playlistId is not null
                && await _subscriptions.IsPlaylistIdTakenAsync(
                    playlistId,
                    exceptSubscription,
                    cancellationToken))
            {
                return "PlaylistId";
            }

            if (magMac is not null
                && await _subscriptions.IsMagMacTakenAsync(
                    magMac,
                    exceptSubscription,
                    cancellationToken))
            {
                return "MagMac";
            }

            if (enigma2Mac is not null
                && await _subscriptions.IsEnigma2MacTakenAsync(
                    enigma2Mac,
                    exceptSubscription,
                    cancellationToken))
            {
                return "Enigma2Mac";
            }

            return null;
        }

        /// <summary>Maps a unique violation to the field of the index that produced it, or rethrows.</summary>
        private static ResellerSubscriptionOutcome MapViolation(
            UniqueViolationException violation,
            Guid subscriptionId = default)
        {
            if (violation.IsConstraint(SubscriptionRules.PlaylistIdIndexName))
            {
                return AlreadyExists("PlaylistId", subscriptionId);
            }

            if (violation.IsConstraint(SubscriptionRules.MagMacIndexName))
            {
                return AlreadyExists("MagMac", subscriptionId);
            }

            if (violation.IsConstraint(SubscriptionRules.Enigma2MacIndexName))
            {
                return AlreadyExists("Enigma2Mac", subscriptionId);
            }

            throw violation;
        }

        private static void Merge(
            Dictionary<string, string[]> source,
            Dictionary<string, string[]> target)
        {
            foreach (var entry in source)
            {
                target[entry.Key] = entry.Value;
            }
        }

        private static ResellerSubscriptionOutcome NotFound(Guid id)
            => new() { Action = ResellerSubscriptionAction.NotFound, SubscriptionId = id };

        private static ResellerSubscriptionOutcome InsufficientCredits()
            => new() { Action = ResellerSubscriptionAction.InsufficientCredits };

        private static ResellerSubscriptionOutcome AlreadyExists(string field, Guid id = default)
            => new()
            {
                Action = ResellerSubscriptionAction.AlreadyExists,
                SubscriptionId = id,
                Errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    [field] = ["Another subscription already holds that value."]
                }
            };

        private static ResellerSubscriptionOutcome Invalid(
            IReadOnlyDictionary<string, string[]> errors,
            Guid id = default)
            => new()
            {
                Action = ResellerSubscriptionAction.Invalid,
                SubscriptionId = id,
                Errors = errors
            };

        /// <summary>
        /// Carries an outcome out of a transaction that must be rolled back rather than committed.
        /// </summary>
        /// <remarks>
        /// A charged write that did not land after the decrement ran is the one case this exists
        /// for: throwing unwinds the transaction, so the money is not kept without the row, and the
        /// outcome still reaches the caller from the outer catch.
        /// </remarks>
        private sealed class ChargeRollbackException : Exception
        {
            public ChargeRollbackException(ResellerSubscriptionOutcome outcome)
                : base("The charged write did not land; the transaction is rolled back.")
            {
                Outcome = outcome;
            }

            public ResellerSubscriptionOutcome Outcome { get; }
        }
    }
}
