using Fluxy.Application.Subscriptions.Utils;
using Fluxy.Core.Persistence.Exceptions;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Servers.Repositories;
using Fluxy.Core.Subscriptions.Commands;
using Fluxy.Core.Subscriptions.Enums;
using Fluxy.Core.Subscriptions.Interfaces;
using Fluxy.Core.Subscriptions.Outcomes;
using Fluxy.Core.Subscriptions.ReadModels;
using Fluxy.Core.Subscriptions.Repositories;
using Fluxy.Core.Subscriptions.Utils;

namespace Fluxy.Application.Subscriptions.Services
{
    /// <summary>
    /// Reads and edits a client's own subscriptions: the owner is forced to the caller's subject and
    /// no query value can widen the page past it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The list passes the subject as <c>ownerId</c> and leaves the issuer unfiltered, so the read
    /// answers every subscription the caller owns regardless of who issued it. The detail read
    /// fetches the row and hands it out only when its owner is the subject; a foreign row and a
    /// missing row are the same null.
    /// </para>
    /// <para>
    /// The edit is strictly bounded: only an existing identifier whose plan is attached and
    /// supports that service may be replaced, never cleared or added, and the two allowlists,
    /// the preferred-server reference and the stored provider lock may be edited on any own row.
    /// Ownership is checked before any field rule, and the service re-checks every capability on
    /// every write rather than trusting the UI. Setting and clearing the preferred server in one
    /// request is refused. The one generator delegates to the installation's existing playlist
    /// minting service and writes nothing.
    /// </para>
    /// </remarks>
    public sealed class ClientSubscriptionService : IClientSubscriptionService
    {
        private readonly ISubscriptionRepository _subscriptions;
        private readonly IServerRepository _servers;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ISubscriptionService _generator;

        /// <summary>
        /// Initializes a new instance of the <see cref="ClientSubscriptionService"/> class.
        /// </summary>
        /// <param name="subscriptions">Repository holding the subscription rows.</param>
        /// <param name="servers">Repository that proves a named preferred server exists.</param>
        /// <param name="unitOfWork">Unit of work committing one edit in one save.</param>
        /// <param name="generator">The one playlist-id minting service.</param>
        public ClientSubscriptionService(
            ISubscriptionRepository subscriptions,
            IServerRepository servers,
            IUnitOfWork unitOfWork,
            ISubscriptionService generator)
        {
            _subscriptions = subscriptions;
            _servers = servers;
            _unitOfWork = unitOfWork;
            _generator = generator;
        }

        /// <inheritdoc />
        public Task<SubscriptionPage> GetPageAsync(
            Guid subject,
            int page,
            int pageSize,
            string? search,
            SubscriptionStatus? status,
            SubscriptionSortField sortBy,
            SubscriptionSortOrder sortOrder,
            CancellationToken cancellationToken = default)
            // The owner is forced, never read from the request: the subject is the only scope
            // this list has, and no creator filter is applied so every own row is answered.
            => _subscriptions.GetPageAsync(
                page,
                pageSize,
                search,
                subject,
                creatorId: null,
                status,
                sortBy,
                sortOrder,
                cancellationToken);

        /// <inheritdoc />
        public async Task<ClientSubscriptionDetail?> GetAsync(
            Guid subject,
            Guid id,
            CancellationToken cancellationToken = default)
        {
            var detail = await _subscriptions.GetAsync(id, cancellationToken);

            if (detail is null || detail.UserId != subject)
            {
                return null;
            }

            return new ClientSubscriptionDetail
            {
                Subscription = detail,
                IdentifierEditing = IdentifierEditingOf(
                    detail.PlaylistId,
                    detail.MagMac,
                    detail.Enigma2Mac,
                    detail)
            };
        }

        /// <inheritdoc />
        public async Task<ClientSubscriptionEditOutcome> UpdateAsync(
            Guid subject,
            Guid id,
            ClientSubscriptionPatch patch,
            CancellationToken cancellationToken = default)
        {
            // Ownership first: a foreign or missing row answers not found before any field is
            // judged. The plan context loaded with this read is what drives the capability check.
            var detail = await _subscriptions.GetAsync(id, cancellationToken);

            if (detail is null || detail.UserId != subject)
            {
                return NotFound(id);
            }

            var current = await _subscriptions.FindForUpdateAsync(id, cancellationToken);

            if (current is null || current.UserId != subject)
            {
                return NotFound(id);
            }

            var editing = IdentifierEditingOf(
                current.PlaylistId,
                current.MagMac,
                current.Enigma2Mac,
                detail);
            var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);

            var playlistId = current.PlaylistId;
            var playlistKind = ClientSubscriptionRules.IdentifierPatchKindOf(patch.PlaylistId);

            if (playlistKind != ClientIdentifierPatchKind.Keep)
            {
                if (!editing.Playlist.Editable)
                {
                    errors["PlaylistId"] = RefusalFor(editing.Playlist.Reason);
                }
                else if (playlistKind == ClientIdentifierPatchKind.RefuseEmpty)
                {
                    errors["PlaylistId"] = ClientSubscriptionRules.IdentifierCannotClearRule;
                }
                else
                {
                    var read = SubscriptionRules.ReadPlaylistId(patch.PlaylistId, errors);

                    if (!errors.ContainsKey("PlaylistId"))
                    {
                        playlistId = read;
                    }
                }
            }

            var magMac = current.MagMac;
            var magKind = ClientSubscriptionRules.IdentifierPatchKindOf(patch.MagMac);

            if (magKind != ClientIdentifierPatchKind.Keep)
            {
                if (!editing.Mag.Editable)
                {
                    errors["MagMac"] = RefusalFor(editing.Mag.Reason);
                }
                else if (magKind == ClientIdentifierPatchKind.RefuseEmpty)
                {
                    errors["MagMac"] = ClientSubscriptionRules.IdentifierCannotClearRule;
                }
                else
                {
                    var read = SubscriptionRules.ReadMac(patch.MagMac, "MagMac", errors);

                    if (!errors.ContainsKey("MagMac"))
                    {
                        magMac = read;
                    }
                }
            }

            var enigma2Mac = current.Enigma2Mac;
            var enigma2Kind = ClientSubscriptionRules.IdentifierPatchKindOf(patch.Enigma2Mac);

            if (enigma2Kind != ClientIdentifierPatchKind.Keep)
            {
                if (!editing.Enigma2.Editable)
                {
                    errors["Enigma2Mac"] = RefusalFor(editing.Enigma2.Reason);
                }
                else if (enigma2Kind == ClientIdentifierPatchKind.RefuseEmpty)
                {
                    errors["Enigma2Mac"] = ClientSubscriptionRules.IdentifierCannotClearRule;
                }
                else
                {
                    var read = SubscriptionRules.ReadMac(patch.Enigma2Mac, "Enigma2Mac", errors);

                    if (!errors.ContainsKey("Enigma2Mac"))
                    {
                        enigma2Mac = read;
                    }
                }
            }

            var ipWhitelist = current.IpWhitelist;

            if (patch.IpWhitelist is not null)
            {
                var (value, ipErrors) = SubscriptionRules.NormalizeIpWhitelist(patch.IpWhitelist);
                Merge(ipErrors, errors);
                ipWhitelist = ClientSubscriptionRules.ResolveAllowlist(current.IpWhitelist, value);
            }

            var userAgents = current.UserAgentWhitelist;

            if (patch.UserAgentWhitelist is not null)
            {
                var (value, agentErrors) =
                    SubscriptionRules.NormalizeUserAgentWhitelist(patch.UserAgentWhitelist);
                Merge(agentErrors, errors);
                userAgents = ClientSubscriptionRules.ResolveAllowlist(
                    current.UserAgentWhitelist,
                    value);
            }

            var preferredServerId = current.PreferredServerId;

            if (patch.PreferredServerId is { } wantedServer)
            {
                if (patch.ClearPreferredServer)
                {
                    errors["ClearPreferredServer"] =
                        ClientSubscriptionRules.PreferredServerContradictionRule;
                }
                else if (await _servers.GetReferenceAsync(wantedServer, cancellationToken) is null)
                {
                    errors["PreferredServerId"] = SubscriptionRules.PreferredServerNotFoundRule;
                }
                else
                {
                    preferredServerId = wantedServer;
                }
            }
            else if (patch.ClearPreferredServer)
            {
                preferredServerId = null;
            }

            var isIspLock = patch.IsIspLock ?? current.IsIspLock;

            if (errors.Count > 0)
            {
                return Invalid(errors, id);
            }

            var playlistChanged = playlistId is not null
                && !string.Equals(playlistId, current.PlaylistId, StringComparison.Ordinal);
            var magChanged = magMac is not null
                && !string.Equals(magMac, current.MagMac, StringComparison.Ordinal);
            var enigma2Changed = enigma2Mac is not null
                && !string.Equals(enigma2Mac, current.Enigma2Mac, StringComparison.Ordinal);

            var duplicate = await FindDuplicateAsync(
                playlistChanged ? playlistId : null,
                magChanged ? magMac : null,
                enigma2Changed ? enigma2Mac : null,
                id,
                cancellationToken);

            if (duplicate is { } duplicatedField)
            {
                return AlreadyExists(duplicatedField, id);
            }

            if (string.Equals(current.PlaylistId, playlistId, StringComparison.Ordinal)
                && string.Equals(current.MagMac, magMac, StringComparison.Ordinal)
                && string.Equals(current.Enigma2Mac, enigma2Mac, StringComparison.Ordinal)
                && current.IpWhitelist.SequenceEqual(ipWhitelist, StringComparer.Ordinal)
                && current.UserAgentWhitelist.SequenceEqual(userAgents, StringComparer.Ordinal)
                && current.PreferredServerId == preferredServerId
                && current.IsIspLock == isIspLock)
            {
                // Unchanged patch: 200 no-op, no save and no updated_at movement.
                return Updated(id);
            }

            var effective = current with
            {
                PlaylistId = playlistId,
                MagMac = magMac,
                Enigma2Mac = enigma2Mac,
                IpWhitelist = ipWhitelist,
                UserAgentWhitelist = userAgents,
                PreferredServerId = preferredServerId,
                IsIspLock = isIspLock
            };

            if (await _subscriptions.UpdateAsync(id, effective, cancellationToken) is false)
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

            return Updated(id);
        }

        /// <inheritdoc />
        public Task<string> GeneratePlaylistIdAsync(CancellationToken cancellationToken = default)
            // The one generator of this installation: the client route delegates rather than
            // minting a second kind of identifier the table would have to accept.
            => _generator.GeneratePlaylistIdAsync(cancellationToken);

        private static ClientIdentifierEditing IdentifierEditingOf(
            string? playlistId,
            string? magMac,
            string? enigma2Mac,
            SubscriptionDetail detail)
        {
            var planPresent = detail.TariffPlanId is not null && detail.Derived is not null;
            var derived = detail.Derived;

            return ClientSubscriptionRules.IdentifierEditing(
                playlistId,
                magMac,
                enigma2Mac,
                planPresent,
                derived?.SupportsPlaylist ?? false,
                derived?.SupportsMag ?? false,
                derived?.SupportsEnigma2 ?? false);
        }

        private static string[] RefusalFor(ClientIdentifierEditReason reason) => reason switch
        {
            ClientIdentifierEditReason.ServiceAbsent =>
                ClientSubscriptionRules.IdentifierServiceAbsentRule,
            ClientIdentifierEditReason.PlanMissing =>
                ClientSubscriptionRules.IdentifierPlanMissingRule,
            ClientIdentifierEditReason.PlanNotSupported =>
                ClientSubscriptionRules.IdentifierPlanNotSupportedRule,
            _ => throw new ArgumentOutOfRangeException(
                nameof(reason),
                reason,
                "An editable capability has no refusal.")
        };

        private async Task<string?> FindDuplicateAsync(
            string? playlistId,
            string? magMac,
            string? enigma2Mac,
            Guid exceptSubscription,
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

        private static ClientSubscriptionEditOutcome MapViolation(
            UniqueViolationException violation,
            Guid id)
        {
            if (violation.IsConstraint(SubscriptionRules.PlaylistIdIndexName))
            {
                return AlreadyExists("PlaylistId", id);
            }

            if (violation.IsConstraint(SubscriptionRules.MagMacIndexName))
            {
                return AlreadyExists("MagMac", id);
            }

            if (violation.IsConstraint(SubscriptionRules.Enigma2MacIndexName))
            {
                return AlreadyExists("Enigma2Mac", id);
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

        private static ClientSubscriptionEditOutcome Updated(Guid id) => new()
        {
            Action = ClientSubscriptionEditAction.Updated,
            SubscriptionId = id
        };

        private static ClientSubscriptionEditOutcome NotFound(Guid id) => new()
        {
            Action = ClientSubscriptionEditAction.NotFound,
            SubscriptionId = id
        };

        private static ClientSubscriptionEditOutcome AlreadyExists(string field, Guid id) => new()
        {
            Action = ClientSubscriptionEditAction.AlreadyExists,
            SubscriptionId = id,
            Errors = new Dictionary<string, string[]>(StringComparer.Ordinal)
            {
                [field] = ["Another subscription already holds that value."]
            }
        };

        private static ClientSubscriptionEditOutcome Invalid(
            IReadOnlyDictionary<string, string[]> errors,
            Guid id) => new()
        {
            Action = ClientSubscriptionEditAction.Invalid,
            SubscriptionId = id,
            Errors = errors
        };
    }
}
