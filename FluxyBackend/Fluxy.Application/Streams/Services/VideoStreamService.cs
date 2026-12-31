using Fluxy.Core.Content.Enums;
using Fluxy.Core.Content.Repositories;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Persistence.Exceptions;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.Core.Persistence.Utils;
using Fluxy.Core.Streams.Commands;
using Fluxy.Core.Streams.Enums;
using Fluxy.Core.Streams.Interfaces;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.ReadModels;
using Fluxy.Core.Streams.Repositories;
using Fluxy.Core.Streams.Utils;
using Fluxy.Core.Servers.ReadModels;
using Fluxy.Core.Servers.Repositories;
using Fluxy.Core.Streaming.Interfaces;
using Fluxy.Core.Transcoding.Repositories;
using Fluxy.Core.Transcoding.Utils;
using Fluxy.Core.Vod.Repositories;
using Microsoft.Extensions.Logging;
using Fluxy.Application.Content.Utils;
using Fluxy.Application.Streams.Utils;

namespace Fluxy.Application.Streams.Services
{
    /// <summary>
    /// Reads the configured streams and changes them on an administrator's behalf.
    /// </summary>
    /// <remarks>
    /// <para>
    /// One rule decides most of what happens here, and it lives in this class rather than at
    /// the call sites so that no second endpoint reaching the same action can forget it:
    /// <b>the type owns the fields only it can use</b>. A permanent, on-demand or redirect
    /// stream carries a list of URLs; a series stream carries the identifier of its series; a
    /// video-playlist stream carries the identifier of one on-demand item; a file-playlist
    /// stream carries a list of paths. Whatever the request also sent in a field the chosen
    /// type does not use is not stored - it is cleared, not refused, because a form whose
    /// operator has just changed the type is still carrying the previous type's values and
    /// would otherwise answer with a refusal for a request nobody meant to make. The other
    /// half of the same rule: the field the type <i>does</i> use is required, and a stream
    /// whose own payload is missing is refused.
    /// </para>
    /// <para>
    /// Two further rules sit beside it. A name is unique <i>within its category</i>, the same
    /// way a category name is unique within its kind of content - two categories are two
    /// sections of a channel list, and "News" under general and "News" under sports are two
    /// channels on two different screens.
    /// </para>
    /// <para>
    /// Nothing here knows about HTTP. Which <see cref="VideoStreamAction"/> becomes a 201 and
    /// which becomes a 409 is the transport layer's business.
    /// </para>
    /// </remarks>
    public sealed class VideoStreamService : IVideoStreamService
    {
        /// <summary>The sentence a file list that holds nothing usable gets.</summary>
        private static readonly string[] FilesRule =
        [
            "Add at least one file, and no more than "
                + VideoStreamLimits.FilePathMaxLength
                + " characters each."
        ];

        /// <summary>The sentence a series stream with no series gets.</summary>
        private static readonly string[] SeriesRule =
        [
            "A series stream needs the identifier of the series it plays."
        ];

        /// <summary>The sentence a video-playlist stream with no items gets.</summary>
        private static readonly string[] VodRule =
        [
            "A video playlist stream needs at least one on-demand video to play."
        ];

        /// <summary>The sentence a playlist longer than the bound gets.</summary>
        private static readonly string[] VodCountRule =
        [
            "A video playlist stream may hold at most "
                + VideoStreamLimits.VodItemsMaxCount
                + " videos."
        ];

        /// <summary>The sentence an identifier that is not a uuid gets.</summary>
        private static readonly string[] IdentifierRule =
        ["That value must be the uuid of the item it names."];

        /// <summary>The sentence a half-configured programme guide gets.</summary>
        private static readonly string[] EpgRule =
        [
            "A programme guide needs both a source and a channel key. Clear the other one " +
                "if the stream carries no guide."
        ];

        /// <summary>The sentence a playlist naming a video that does not exist gets.</summary>
        private static readonly string[] VodItemsRule =
        [
            "Every on-demand video in the playlist must be an existing video."
        ];

        /// <summary>The sentence a guide source that names no existing source gets.</summary>
        private static readonly string[] EpgSourceRule =
        [
            "There is no programme guide source with that identifier."
        ];

        /// <summary>The sentence a transcoding profile that names no existing profile gets.</summary>
        private static string[] TranscodingProfileRule => TranscodingProfileReference.UnknownRule;

        private readonly IVideoStreamRepository _streams;
        private readonly IEpgSourceRepository _epgSources;
        private readonly IVodRepository _videos;
        private readonly IBouquetRepository _bouquets;
        private readonly ITranscodingProfileRepository _transcodingProfiles;
        private readonly IServerRepository _servers;
        private readonly IStreamProcessSupervisor _processes;
        private readonly IUnitOfWork _unitOfWork;
        private readonly ILogger<VideoStreamService>? _logger;
        private readonly IArchiveRecordingHook? _archive;

        /// <summary>
        /// Initializes a new instance of the <see cref="VideoStreamService"/> class.
        /// </summary>
        /// <param name="streams">Repository holding the streams and their two lists.</param>
        /// <param name="epgSources">
        /// Repository that answers whether the guide source a stream names exists.
        /// </param>
        /// <param name="videos">
        /// Repository that answers whether the videos a playlist names exist.
        /// </param>
        /// <param name="bouquets">
        /// Repository that answers whether the bouquets a stream names exist, and stages the
        /// membership rows that tie the two together.
        /// </param>
        /// <param name="transcodingProfiles">
        /// Repository that answers whether the transcoding profile a stream names exists.
        /// </param>
        /// <param name="servers">
        /// Repository that answers whether the servers a stream names exist, and reads the one
        /// flag the permanence rule turns on.
        /// </param>
        /// <param name="processes">Supervisor owning generated stream processes.</param>
        /// <param name="unitOfWork">Commits the changes one operation stages.</param>
        /// <param name="logger">Optional logger for safe compensation-failure markers.</param>
        /// <param name="archive">Optional archive seam notified after type/archive changes.</param>
        public VideoStreamService(
            IVideoStreamRepository streams,
            IEpgSourceRepository epgSources,
            IVodRepository videos,
            IBouquetRepository bouquets,
            ITranscodingProfileRepository transcodingProfiles,
            IServerRepository servers,
            IStreamProcessSupervisor processes,
            IUnitOfWork unitOfWork,
            ILogger<VideoStreamService>? logger = null,
            IArchiveRecordingHook? archive = null)
        {
            _streams = streams;
            _epgSources = epgSources;
            _videos = videos;
            _bouquets = bouquets;
            _transcodingProfiles = transcodingProfiles;
            _servers = servers;
            _processes = processes;
            _unitOfWork = unitOfWork;
            _logger = logger;
            _archive = archive;
        }

        /// <inheritdoc />
        public Task<VideoStreamPage> GetPageAsync(
            int page,
            int pageSize,
            string? search,
            Guid? categoryId,
            VideoStreamStatus? status,
            VideoStreamType? type,
            VideoStreamSortField sortBy,
            VideoStreamSortOrder sortOrder,
            CancellationToken cancellationToken = default)
            => _streams.GetPageAsync(
                page,
                pageSize,
                search,
                categoryId,
                status,
                type,
                sortBy,
                sortOrder,
                cancellationToken);

        /// <inheritdoc />
        public Task<VideoStream?> GetAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => _streams.GetAsync(id, cancellationToken);

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> CreateAsync(
            NewVideoStream input,
            CancellationToken cancellationToken = default)
        {
            var errors = ValidateShape(
                input.Name,
                input.Type,
                input.Status,
                input.CategoryId,
                input.DelayMinutes,
                input.ArchiveDays,
                input.SeriesId,
                input.VodItems,
                input.EpgSourceId,
                input.EpgChannelKey,
                input.RestreamUserAgent,
                input.RestreamProxy,
                input.Sources,
                input.Files);

            if (errors.Count > 0)
            {
                return Invalid(errors);
            }

            // A guide source is a row of this database, so a stream may only name one that
            // exists - the foreign key would refuse it anyway, and a refusal here names the
            // field instead of failing at the write.
            if (VideoStreamEpg.Configured(input.EpgSourceId, input.EpgChannelKey)
                && await _epgSources.ExistsAsync(input.EpgSourceId!.Value, cancellationToken) is false)
            {
                return Invalid(Field(nameof(NewVideoStream.EpgSourceId), EpgSourceRule));
            }

            // A transcoding profile is a row of this database as well: a stream may only name one
            // that exists, and a refusal here names the field instead of failing at the write.
            if (input.TranscodingProfileId is { } createProfileId
                && await _transcodingProfiles.ExistsAsync(createProfileId, cancellationToken) is false)
            {
                return Invalid(Field(nameof(NewVideoStream.TranscodingProfileId), TranscodingProfileRule));
            }

            // Both servers are rows of this database as well. The existence check names the field
            // it came in under, and the transcoding one is read rather than probed because the
            // permanence rule below turns on its `timeshiftOnly` flag.
            ServerReference? createTranscodingServer = null;

            if (input.TranscodingServerId is { } createTranscodingServerId)
            {
                createTranscodingServer = await _servers.GetReferenceAsync(
                    createTranscodingServerId,
                    cancellationToken);

                if (createTranscodingServer is null)
                {
                    return Invalid(
                        Field(nameof(NewVideoStream.TranscodingServerId), VideoStreamRules.UnknownServerRule));
                }
            }

            if (input.ArchiveServerId is { } createArchiveServerId
                && await _servers.GetReferenceAsync(createArchiveServerId, cancellationToken) is null)
            {
                return Invalid(Field(nameof(NewVideoStream.ArchiveServerId), VideoStreamRules.UnknownServerRule));
            }

            // The merged-state rule: a permanent stream's transcoder has to serve live content.
            // The stream is judged as the row it will become, which on a create is the request.
            if (input.Type is VideoStreamType.Permanent
                && createTranscodingServer is { TimeshiftOnly: true })
            {
                return Invalid(
                    Field(
                        nameof(NewVideoStream.TranscodingServerId),
                        VideoStreamRules.TimeshiftOnlyTranscoderRule));
            }

            // Every video a playlist names has to exist, for the reason the guide source above
            // does: the membership rows carry a real foreign key, so a missing one would be
            // refused at the write - and a refusal naming the field is worth more to the
            // operator than a provider's exception.
            if (!await VideosExistAsync(input.VodItems, cancellationToken))
            {
                return Invalid(Field(nameof(NewVideoStream.VodItems), VodItemsRule));
            }

            // The category is checked after the shape rather than before it, because a body
            // that already broke a rule of its own has nothing to say about the database yet -
            // and a category that is not a category of video streams is refused rather than
            // accepted with a stream filed where no stream is ever shown.
            if (await _streams.CategoryIsUsableAsync(input.CategoryId, cancellationToken) is false)
            {
                return Invalid(new Dictionary<string, string[]>(StringComparer.Ordinal)
                {
                    [nameof(NewVideoStream.CategoryId)] = VideoStreamRules.CategoryRule
                });
            }

            if (await _streams.IsNameTakenAsync(
                input.Name.Trim(),
                input.CategoryId,
                exceptStream: null,
                cancellationToken))
            {
                return AlreadyExists(nameof(NewVideoStream.Name));
            }

            // The bouquets are a picker on the stream's own form, so a body naming one that does
            // not exist is refused with the field named rather than failing at the write.
            if (!await BouquetMembership.AreKnownAsync(_bouquets, input.BouquetIds, cancellationToken))
            {
                return Invalid(Field(nameof(NewVideoStream.BouquetIds), VideoStreamRules.BouquetsRule));
            }

            var stream = BuildWrite(
                input.Name.Trim(),
                input.Type,
                input.Status,
                input.CategoryId,
                input.LogoUrl,
                input.Enigma2Sid,
                input.DelayMinutes,
                input.SeriesId,
                input.VodItems,
                input.EpgSourceId,
                input.EpgChannelKey,
                input.ArchiveDays,
                input.RestreamUserAgent,
                input.RestreamProxy,
                input.RestreamCookies,
                input.RestreamHeaders,
                input.Sources,
                input.Files,
                input.TranscodingProfileId,
                input.TranscodingServerId,
                input.ArchiveServerId);

            var streamId = await _streams.AddAsync(stream, cancellationToken);

            // Staged before the save, so the row and the packages it joined are written by one
            // SaveChanges: a stream that joined half its bouquets because the second write
            // failed is a row nobody asked for.
            await BouquetMembership.StageAsync(
                _bouquets,
                ContentType.VideoStream,
                streamId,
                input.BouquetIds,
                cancellationToken);

            if (await SaveAsync(cancellationToken) is { } createFailure)
            {
                // A name another request took between the check above and this write. The
                // answer is the same one the check would have given - but only when the name
                // index is what was refused; any other unique index is a bug in this service,
                // and answering "that name is taken" for one would hide it behind a sentence
                // about something else entirely.
                return createFailure.IsConstraint(VideoStreamRules.NameIndexName)
                    ? AlreadyExists(nameof(NewVideoStream.Name))
                    : throw createFailure;
            }

            return new VideoStreamOutcome
            {
                Action = VideoStreamAction.Created,
                StreamId = streamId
            };
        }

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> UpdateAsync(
            Guid id,
            VideoStreamPatch patch,
            CancellationToken cancellationToken = default)
        {
            // The read brings both lists with the row, and that is load-bearing rather than an
            // optimisation: the replacement below decides what to delete by comparing against
            // what the row already holds, and an unloaded collection reads as *empty* - so the
            // comparison always differed and the fresh rows were inserted over the ones still
            // in the table.
            var stream = await _streams.FindForUpdateAsync(id, cancellationToken);

            if (stream is null)
            {
                return NotFound(id);
            }

            // Merged first and judged afterwards, so the rules below see the row as it is
            // about to become rather than as it was. Every "absent means leave it alone" of
            // the patch is resolved here, in one place.
            var name = patch.Name is null ? stream.Name : patch.Name.Trim();
            var type = patch.Type ?? stream.Type;
            var status = patch.Status ?? stream.Status;
            var categoryId = patch.CategoryId ?? stream.CategoryId;
            var delayMinutes = patch.DelayMinutes ?? stream.DelayMinutes;
            var logoUrl = MergeText(patch.LogoUrl, stream.LogoUrl);
            var enigma2Sid = MergeText(patch.Enigma2Sid, stream.Enigma2Sid);
            var epgChannelKey = MergeText(patch.EpgChannelKey, stream.EpgChannelKey);
            var restreamUserAgent = MergeText(patch.RestreamUserAgent, stream.RestreamUserAgent);
            var restreamProxy = MergeText(patch.RestreamProxy, stream.RestreamProxy);
            var restreamCookies = MergeText(patch.RestreamCookies, stream.RestreamCookies);
            var restreamHeaders = MergeText(patch.RestreamHeaders, stream.RestreamHeaders);

            // The three references travel as text so that "clear" and "keep" are two different
            // answers; this is where the text stops being text.
            if (!TryMergeIdentifier(patch.SeriesId, stream.SeriesId, out var seriesId, out var seriesError))
            {
                return Invalid(Field(nameof(VideoStreamPatch.SeriesId), seriesError ?? IdentifierRule), id);
            }

            if (!TryMergeIdentifier(patch.EpgSourceId, stream.EpgSourceId, out var epgSourceId, out var epgError))
            {
                return Invalid(Field(nameof(VideoStreamPatch.EpgSourceId), epgError ?? IdentifierRule), id);
            }

            if (!TryMergeIdentifier(
                patch.TranscodingProfileId,
                stream.TranscodingProfileId,
                out var transcodingProfileId,
                out var profileError))
            {
                return Invalid(
                    Field(nameof(VideoStreamPatch.TranscodingProfileId), profileError ?? IdentifierRule),
                    id);
            }

            // The two servers follow the same three-state convention the profile above does.
            if (!TryMergeIdentifier(
                patch.TranscodingServerId,
                stream.TranscodingServerId,
                out var transcodingServerId,
                out var transcodingServerError))
            {
                return Invalid(
                    Field(
                        nameof(VideoStreamPatch.TranscodingServerId),
                        transcodingServerError ?? IdentifierRule),
                    id);
            }

            if (!TryMergeIdentifier(
                patch.ArchiveServerId,
                stream.ArchiveServerId,
                out var archiveServerId,
                out var archiveServerError))
            {
                return Invalid(
                    Field(
                        nameof(VideoStreamPatch.ArchiveServerId),
                        archiveServerError ?? IdentifierRule),
                    id);
            }

            // The lists take the shape the caller sent: absent keeps, empty clears, anything
            // else replaces wholesale. Replacing is what makes the order on the operator's
            // screen the order the relay plays in.
            var sources = patch.Sources ?? stream.Sources;
            var files = patch.Files ?? stream.Files;
            var vodItems = patch.VodItems ?? stream.VodItems;
            var archiveDays = patch.ArchiveDays ?? stream.ArchiveDays;

            var errors = ValidateShape(
                name,
                type,
                status,
                categoryId,
                delayMinutes,
                archiveDays,
                seriesId,
                vodItems,
                epgSourceId,
                epgChannelKey,
                restreamUserAgent,
                restreamProxy,
                sources,
                files);

            if (errors.Count > 0)
            {
                return Invalid(errors, id);
            }

            // The merged pair is checked against the source table for the reason the create is:
            // a guide whose source does not exist is a key nothing will ever look up.
            if (VideoStreamEpg.Configured(epgSourceId, epgChannelKey)
                && await _epgSources.ExistsAsync(epgSourceId!.Value, cancellationToken) is false)
            {
                return Invalid(
                    Field(nameof(VideoStreamPatch.EpgSourceId), EpgSourceRule),
                    id);
            }

            // The merged profile reference is checked against the profile table for the reason
            // the guide source above is: a key that names no row would be refused at the write,
            // and a refusal naming the field is worth more to the operator.
            if (transcodingProfileId is { } updateProfileId
                && await _transcodingProfiles.ExistsAsync(updateProfileId, cancellationToken) is false)
            {
                return Invalid(
                    Field(nameof(VideoStreamPatch.TranscodingProfileId), TranscodingProfileRule),
                    id);
            }

            // Both server references are checked against the server table, and the transcoding one
            // is read because the permanence rule below turns on its flag. The check runs on the
            // merged value, not on the patch: a stream whose stored binding is now invalid must be
            // refused when a save would re-validate it.
            ServerReference? transcodingServer = null;

            if (transcodingServerId is { } updateTranscodingServerId)
            {
                transcodingServer = await _servers.GetReferenceAsync(
                    updateTranscodingServerId,
                    cancellationToken);

                if (transcodingServer is null)
                {
                    return Invalid(
                        Field(nameof(VideoStreamPatch.TranscodingServerId), VideoStreamRules.UnknownServerRule),
                        id);
                }
            }

            if (archiveServerId is { } updateArchiveServerId
                && await _servers.GetReferenceAsync(updateArchiveServerId, cancellationToken) is null)
            {
                return Invalid(
                    Field(nameof(VideoStreamPatch.ArchiveServerId), VideoStreamRules.UnknownServerRule),
                    id);
            }

            // The merged-state rule: a row that ends up permanent may not keep a timeshift-only
            // transcoder. It is judged after the merge, so a type change to permanent over an
            // existing binding is refused here exactly as a patch that names the server is. A
            // transition away from permanent keeps both bindings (owner decision O4) and is not
            // re-validated.
            if (type is VideoStreamType.Permanent && transcodingServer is { TimeshiftOnly: true })
            {
                return Invalid(
                    Field(nameof(VideoStreamPatch.TranscodingServerId), VideoStreamRules.TimeshiftOnlyTranscoderRule),
                    id);
            }

            // The playlist's videos are checked for the reason the guide source above is, and
            // against the merged list rather than the patch: a stream whose kind is the
            // playlist and whose stored list is empty is refused here as well, which is what
            // stops an edit that only changed the kind from saving a playlist of nothing.
            if (!await VideosExistAsync(vodItems, cancellationToken))
            {
                return Invalid(Field(nameof(VideoStreamPatch.VodItems), VodItemsRule), id);
            }

            if (await _streams.CategoryIsUsableAsync(categoryId, cancellationToken) is false)
            {
                return Invalid(
                    Field(nameof(VideoStreamPatch.CategoryId), VideoStreamRules.CategoryRule),
                    id);
            }

            if (await _streams.IsNameTakenAsync(name, categoryId, id, cancellationToken))
            {
                return AlreadyExists(nameof(VideoStreamPatch.Name), id);
            }

            // Null keeps every link, an empty list leaves every bouquet: the two are different
            // answers and the patch convention keeps them apart.
            if (!await BouquetMembership.AreKnownAsync(_bouquets, patch.BouquetIds, cancellationToken))
            {
                return Invalid(Field(nameof(VideoStreamPatch.BouquetIds), VideoStreamRules.BouquetsRule), id);
            }

            var write = BuildWrite(
                name,
                type,
                status,
                categoryId,
                logoUrl,
                enigma2Sid,
                delayMinutes,
                seriesId,
                vodItems,
                epgSourceId,
                epgChannelKey,
                archiveDays,
                restreamUserAgent,
                restreamProxy,
                restreamCookies,
                restreamHeaders,
                sources,
                files,
                transcodingProfileId,
                transcodingServerId,
                archiveServerId);

            // A generated-family row whose kind changes must not leave its supervised process
            // or retry loop running against the old payload; tear it down before the row write,
            // refuse the write when termination is unconfirmed, and restore the runtime if the
            // catalogue save itself fails (a name collision or a database error changed nothing).
            var teardownPerformed = false;
            var restoreOnFailure = false;

            if (stream.Type != type
                && (IsGenerated(stream.Type) || IsGenerated(type) || _processes.HasRuntime(id)))
            {
                if (!await _processes.TeardownAsync(id, cancellationToken))
                {
                    return ProcessUnavailable(id);
                }

                teardownPerformed = true;
                restoreOnFailure = IsGenerated(stream.Type) && stream.Status is VideoStreamStatus.Running;
            }

            try
            {
                await _streams.UpdateAsync(id, write, cancellationToken);

                // Inside the same unit of work as the row itself, so a failure rolls both back.
                await BouquetMembership.StageAsync(
                    _bouquets,
                    ContentType.VideoStream,
                    id,
                    patch.BouquetIds,
                    cancellationToken);

                if (await SaveAsync(cancellationToken) is { } updateFailure)
                {
                    if (teardownPerformed && restoreOnFailure)
                    {
                        await TryRestoreRuntimeAsync(id);
                    }

                    // Only the name index may be answered as a name conflict. The other two
                    // unique indexes are on the two position columns, and a violation of either
                    // is this service writing its own lists wrongly - reporting one as "that name
                    // is taken" is how the bug below stayed hidden for as long as it did, and it
                    // sent the search to the uniqueness rule instead of to the write.
                    return updateFailure.IsConstraint(VideoStreamRules.NameIndexName)
                        ? AlreadyExists(nameof(VideoStreamPatch.Name), id)
                        : throw updateFailure;
                }
            }
            catch (Exception)
            {
                if (teardownPerformed && restoreOnFailure)
                {
                    await TryRestoreRuntimeAsync(id);
                }

                throw;
            }

            if (_archive is not null
                && (stream.Type is VideoStreamType.Permanent || type is VideoStreamType.Permanent)
                && (stream.Type != type || stream.ArchiveDays != archiveDays))
            {
                try
                {
                    await _archive.OnStreamConfigurationChangedAsync(id, CancellationToken.None);
                }
                catch (Exception exception)
                {
                    _logger?.LogWarning(
                        "Notifying the archive hook after updating stream {StreamId} failed ({ErrorType}).",
                        id,
                        exception.GetType().Name);
                }
            }

            return new VideoStreamOutcome
            {
                Action = VideoStreamAction.Updated,
                StreamId = id
            };
        }

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> DeleteAsync(
            Guid id,
            CancellationToken cancellationToken = default)
        {
            var stream = await _streams.GetAsync(id, cancellationToken);

            if (stream is null)
            {
                return NotFound(id);
            }

            var teardownPerformed = false;

            if (IsGenerated(stream.Type)
                || _processes.HasRuntime(id)
                || stream.ProcessPid is not null)
            {
                if (!await _processes.TeardownAsync(id, cancellationToken))
                {
                    return ProcessUnavailable(id);
                }

                teardownPerformed = true;
            }

            var restoreOnFailure = teardownPerformed
                && IsGenerated(stream.Type)
                && stream.Status is VideoStreamStatus.Running;

            try
            {
                // The two lists go with it through the foreign keys' cascade, so this is one
                // removal rather than three - and deleting the rows rather than leaving them
                // behind is what keeps "the rows a stream has are its list" true after the stream
                // is gone.
                if (!await _streams.RemoveAsync(id, cancellationToken))
                {
                    if (restoreOnFailure)
                    {
                        await TryRestoreRuntimeAsync(id);
                    }

                    return NotFound(id);
                }

                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }
            catch (Exception)
            {
                if (restoreOnFailure)
                {
                    await TryRestoreRuntimeAsync(id);
                }

                throw;
            }

            return new VideoStreamOutcome
            {
                Action = VideoStreamAction.Removed,
                StreamId = id
            };
        }

        private async Task TryRestoreRuntimeAsync(Guid id)
        {
            try
            {
                var outcome = await _processes.StartAsync(id, CancellationToken.None);

                if (outcome.Action is VideoStreamAction.ProcessUnavailable)
                {
                    _logger?.LogWarning(
                        "Restoring stream {StreamId} after a failed catalogue write returned {Action}.",
                        id,
                        outcome.Action);
                }
            }
            catch (Exception exception)
            {
                _logger?.LogWarning(
                    "Restoring stream {StreamId} after a failed catalogue write failed ({ErrorType}).",
                    id,
                    exception.GetType().Name);
            }
        }

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> StartAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => await IsGeneratedAsync(id, cancellationToken)
                ? await _processes.StartAsync(id, cancellationToken)
                : await SetStatusAsync(id, VideoStreamStatus.Running, VideoStreamAction.Started, cancellationToken);

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> StopAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => await IsGeneratedAsync(id, cancellationToken)
                ? await _processes.StopAsync(id, cancellationToken)
                : await SetStatusAsync(id, VideoStreamStatus.Stopped, VideoStreamAction.Stopped, cancellationToken);

        /// <inheritdoc />
        public async Task<VideoStreamOutcome> RestartAsync(
            Guid id,
            CancellationToken cancellationToken = default)
            => await IsGeneratedAsync(id, cancellationToken)
                ? await _processes.RestartAsync(id, cancellationToken)
                : await SetStatusAsync(id, VideoStreamStatus.Running, VideoStreamAction.Restarted, cancellationToken);

        private async Task<bool> IsGeneratedAsync(Guid id, CancellationToken cancellationToken)
        {
            var stream = await _streams.GetAsync(id, cancellationToken);

            return stream is not null && IsGenerated(stream.Type);
        }

        private static bool IsGenerated(VideoStreamType type)
            => type is VideoStreamType.Permanent
                or VideoStreamType.OnlineSeries
                or VideoStreamType.VodPlaylist
                or VideoStreamType.FilePlaylist;

        /// <summary>Writes one status to one stream, which is all starting, stopping and restarting do.</summary>
        /// <remarks>
        /// Starting a stream that is already running is a success rather than a complaint: the
        /// row says what the operator asked it to say, and refusing would make a double click
        /// look like a failure of the thing the visitor was trying to achieve.
        ///
        /// The active source is deliberately left alone. It is what the relaying process reports
        /// back, and clearing it here would be this side claiming the process answered when
        /// nothing has asked it anything.
        /// </remarks>
        private async Task<VideoStreamOutcome> SetStatusAsync(
            Guid id,
            VideoStreamStatus status,
            VideoStreamAction action,
            CancellationToken cancellationToken)
        {
            var previous = await _streams.SetStatusAsync(id, status, cancellationToken);

            if (previous is null)
            {
                return NotFound(id);
            }

            if (previous != status)
            {
                await _unitOfWork.SaveChangesAsync(cancellationToken);
            }

            return new VideoStreamOutcome { Action = action, StreamId = id };
        }

        /// <summary>Checks everything about a stream that can be judged from the request alone.</summary>
        /// <remarks>
        /// The category is deliberately not checked here - whether that identifier names a row
        /// is a question about the database, and it is asked once the body has proved it is
        /// worth asking about.
        /// </remarks>
        private static Dictionary<string, string[]> ValidateShape(
            string name,
            VideoStreamType type,
            VideoStreamStatus status,
            Guid categoryId,
            int delayMinutes,
            int archiveDays,
            Guid? seriesId,
            IReadOnlyList<Guid> vodItems,
            Guid? epgSourceId,
            string? epgChannelKey,
            string? restreamUserAgent,
            string? restreamProxy,
            IReadOnlyList<string> sources,
            IReadOnlyList<string> files)
        {
            var errors = VideoStreamRules.ValidateCommon(
                type,
                status,
                categoryId,
                delayMinutes,
                archiveDays,
                restreamUserAgent,
                restreamProxy);

            if (!VideoStreamRules.IsUsableName(name))
            {
                errors[nameof(NewVideoStream.Name)] = VideoStreamRules.NameRule;
            }

            // A guide is two facts, and a stream that names only one of them names neither -
            // so a half-configured pair is refused rather than stored as "no guide", which
            // would tell the operator the form had not been saved.
            if (epgSourceId is null ^ string.IsNullOrWhiteSpace(epgChannelKey))
            {
                errors[nameof(NewVideoStream.EpgSourceId)] = EpgRule;
                errors[nameof(NewVideoStream.EpgChannelKey)] = EpgRule;
            }

            switch (type)
            {
                case VideoStreamType.Permanent:
                case VideoStreamType.OnDemand:
                case VideoStreamType.Redirect:
                    if (!VideoStreamRules.HasUsableEntries(sources, VideoStreamLimits.SourceUrlMaxLength))
                    {
                        errors[nameof(NewVideoStream.Sources)] = VideoStreamRules.SourcesRule;
                    }

                    break;

                case VideoStreamType.OnlineSeries:
                    if (seriesId is null)
                    {
                        errors[nameof(NewVideoStream.SeriesId)] = SeriesRule;
                    }

                    break;

                case VideoStreamType.VodPlaylist:
                    if (vodItems.Count == 0)
                    {
                        errors[nameof(NewVideoStream.VodItems)] = VodRule;
                    }
                    else if (vodItems.Count > VideoStreamLimits.VodItemsMaxCount)
                    {
                        errors[nameof(NewVideoStream.VodItems)] = VodCountRule;
                    }

                    break;

                case VideoStreamType.FilePlaylist:
                    if (!VideoStreamRules.HasUsableEntries(files, VideoStreamLimits.FilePathMaxLength))
                    {
                        errors[nameof(NewVideoStream.Files)] = FilesRule;
                    }

                    break;
            }

            return errors;
        }

        /// <summary>
        /// Turns the request's lists and type into the values the repository writes.
        /// </summary>
        /// <remarks>
        /// Clearing the fields the type does not own is this method's whole point: it is the
        /// one place that decides, from the merged type, which list survives and which becomes
        /// empty. Blank entries are dropped and every survivor is trimmed, because the columns
        /// store what the relay will actually use.
        /// </remarks>
        private static VideoStreamWrite BuildWrite(
            string name,
            VideoStreamType type,
            VideoStreamStatus status,
            Guid categoryId,
            string? logoUrl,
            string? enigma2Sid,
            int delayMinutes,
            Guid? seriesId,
            IReadOnlyList<Guid> vodItems,
            Guid? epgSourceId,
            string? epgChannelKey,
            int archiveDays,
            string? restreamUserAgent,
            string? restreamProxy,
            string? restreamCookies,
            string? restreamHeaders,
            IReadOnlyList<string> sources,
            IReadOnlyList<string> files,
            Guid? transcodingProfileId,
            Guid? transcodingServerId,
            Guid? archiveServerId)
        {
            var hasEpg = epgSourceId is not null
                && !string.IsNullOrWhiteSpace(epgChannelKey);

            return new VideoStreamWrite
            {
                Name = name,
                Type = type,
                Status = status,
                CategoryId = categoryId,
                LogoUrl = VideoStreamRules.NullIfBlank(logoUrl),
                Enigma2Sid = VideoStreamRules.NullIfBlank(enigma2Sid),
                DelayMinutes = delayMinutes,
                SeriesId = type is VideoStreamType.OnlineSeries ? seriesId : null,
                VodItems = type is VideoStreamType.VodPlaylist ? vodItems : [],
                EpgSourceId = hasEpg ? epgSourceId : null,
                EpgChannelKey = hasEpg ? epgChannelKey!.Trim() : null,
                ArchiveDays = type is VideoStreamType.Permanent ? archiveDays : 0,
                RestreamUserAgent = VideoStreamRules.NullIfBlank(restreamUserAgent),
                RestreamProxy = VideoStreamRules.NullIfBlank(restreamProxy),
                RestreamCookies = VideoStreamRules.NullIfBlank(restreamCookies),
                RestreamHeaders = VideoStreamRules.NullIfBlank(restreamHeaders),
                Sources = VideoStreamRules.IsUrlKind(type)
                    ? CleanList(sources)
                    : Array.Empty<string>(),
                Files = type is VideoStreamType.FilePlaylist
                    ? CleanList(files)
                    : Array.Empty<string>(),
                TranscodingProfileId = transcodingProfileId,
                TranscodingServerId = transcodingServerId,
                ArchiveServerId = archiveServerId
            };
        }

        /// <summary>Drops blank entries and trims every survivor.</summary>
        private static IReadOnlyList<string> CleanList(IReadOnlyList<string> entries)
            => entries
                .Where(entry => !string.IsNullOrWhiteSpace(entry))
                .Select(entry => entry.Trim())
                .ToList();

        /// <summary>Whether every video a playlist names exists.</summary>
        /// <remarks>
        /// Answered by one probe rather than one per entry: a playlist may name hundreds of
        /// videos, and the question is about the set as a whole.
        /// </remarks>
        private async Task<bool> VideosExistAsync(
            IReadOnlyList<Guid> vodItems,
            CancellationToken cancellationToken)
        {
            if (vodItems.Count == 0)
            {
                return true;
            }

            var existing = await _videos.GetExistingIdsAsync(vodItems, cancellationToken);

            return vodItems.All(existing.Contains);
        }

        /// <summary>Writes the staged changes, interpreting the one failure that is expected.</summary>
        /// <returns>Null when it was written, or the exception when a unique index refused it.</returns>
        /// <remarks>
        /// Any unique violation is returned rather than thrown here, and the callers sort them:
        /// Only <see cref="VideoStreamRules.NameIndexName"/> becomes a name conflict, everything
        /// else is rethrown so a bug in the list writer cannot wear the sentence about a taken
        /// name.
        /// </remarks>
        private async Task<UniqueViolationException?> SaveAsync(CancellationToken cancellationToken)
            => await _unitOfWork.TrySaveAsync(cancellationToken);

        /// <summary>
        /// Resolves one nullable text field of a change: absent keeps, empty clears, anything
        /// else is trimmed and stored.
        /// </summary>
        private static string? MergeText(string? sent, string? stored)
        {
            if (sent is null)
            {
                return stored;
            }

            return string.IsNullOrWhiteSpace(sent) ? null : sent.Trim();
        }

        /// <summary>
        /// Resolves one nullable identifier of a change, where the text form answers "keep"
        /// and "clear" without a second field to tell them apart.
        /// </summary>
        /// <param name="sent">What the caller sent: null keeps, empty clears, a uuid sets.</param>
        /// <param name="stored">What the row holds.</param>
        /// <param name="value">The resolved value.</param>
        /// <param name="error">The sentence to refuse with, when the text is not a uuid.</param>
        /// <returns>False when the text names no identifier at all.</returns>
        private static bool TryMergeIdentifier(
            string? sent,
            Guid? stored,
            out Guid? value,
            out string[]? error)
        {
            error = null;

            if (sent is null)
            {
                value = stored;
                return true;
            }

            if (string.IsNullOrWhiteSpace(sent))
            {
                value = null;
                return true;
            }

            if (!Guid.TryParse(sent.Trim(), out var parsed))
            {
                value = null;
                error = IdentifierRule;
                return false;
            }

            value = parsed;
            return true;
        }

        /// <summary>One field's worth of rejections, keyed by the C# property name.</summary>
        private static Dictionary<string, string[]> Field(string name, string[] sentences)
            => new(StringComparer.Ordinal) { [name] = sentences };

        private static VideoStreamOutcome ProcessUnavailable(Guid id)
            => new() { Action = VideoStreamAction.ProcessUnavailable, StreamId = id };

        private static VideoStreamOutcome NotFound(Guid id)
            => new() { Action = VideoStreamAction.NotFound, StreamId = id };

        private static VideoStreamOutcome AlreadyExists(string field, Guid id = default)
            => new()
            {
                Action = VideoStreamAction.AlreadyExists,
                StreamId = id,
                Errors = Field(field, ["Another stream of this category already has that name."])
            };

        private static VideoStreamOutcome Invalid(
            IReadOnlyDictionary<string, string[]> errors,
            Guid id = default)
            => new() { Action = VideoStreamAction.Invalid, StreamId = id, Errors = errors };
    }
}
