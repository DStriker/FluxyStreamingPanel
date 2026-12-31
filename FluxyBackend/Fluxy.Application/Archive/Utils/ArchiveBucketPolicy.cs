using Fluxy.Core.Archive.Enums;
using Fluxy.Core.Archive.Models;
using Fluxy.Core.Epg.Repositories;
using Fluxy.Core.Settings.Interfaces;
using Fluxy.Core.Streaming.Options;
using Fluxy.Core.Streams.Models;
using Fluxy.Core.Streams.Utils;

namespace Fluxy.Application.Archive.Utils
{
    /// <summary>
    /// Resolves the archive bucket of one chunk start: the exact EPG programme when the stream's
    /// configured guide pair has a programme containing the instant, otherwise the installation
    /// timezone wall-clock hour with the instant's UTC offset, and applies the per-file cap.
    /// </summary>
    public sealed class ArchiveBucketPolicy
    {
        private readonly IEpgDataRepository _epg;
        private readonly ISettingsSnapshotProvider _settings;
        private readonly StreamingOptions _options;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveBucketPolicy"/> class.
        /// </summary>
        public ArchiveBucketPolicy(
            IEpgDataRepository epg,
            ISettingsSnapshotProvider settings,
            StreamingOptions options)
        {
            _epg = epg;
            _settings = settings;
            _options = options;
        }

        /// <summary>
        /// Resolves the bucket for one chunk start using the stream's exact guide pair when
        /// configured and present, otherwise the hourly fallback.
        /// </summary>
        /// <param name="epgSourceId">Stream guide source identifier, or null.</param>
        /// <param name="epgChannelKey">Stream channel key, or null.</param>
        /// <param name="chunkStart">Absolute instant the chunk starts at.</param>
        /// <param name="cancellationToken">Token to cancel the guide lookup.</param>
        public async Task<ArchiveBucket> ResolveAsync(
            Guid? epgSourceId,
            string? epgChannelKey,
            DateTimeOffset chunkStart,
            CancellationToken cancellationToken = default)
        {
            var instant = chunkStart.ToUniversalTime();

            if (VideoStreamEpg.Configured(epgSourceId, epgChannelKey))
            {
                var programme = await _epg.FindProgrammeAtAsync(
                    epgSourceId!.Value,
                    epgChannelKey!.Trim(),
                    instant,
                    cancellationToken);

                if (programme is not null)
                {
                    return new ArchiveBucket
                    {
                        Kind = ArchiveRecordingKind.EpgProgramme,
                        Key = $"epg:{programme.StartDate.UtcTicks}:{programme.EndDate.UtcTicks}",
                        ProgrammeEpgDataId = programme.Id,
                        ProgrammeTitle = programme.Title,
                        ProgrammeStart = programme.StartDate,
                        ProgrammeEnd = programme.EndDate,
                        EpgSourceId = epgSourceId,
                        EpgChannelKey = epgChannelKey!.Trim()
                    };
                }
            }

            return Hourly(instant);
        }

        /// <summary>Whether a chunk starts at or beyond the per-file duration cap.</summary>
        /// <param name="recordingStartedAt">Start instant of the active recording.</param>
        /// <param name="chunkStart">Start instant of the next chunk.</param>
        public bool IsCapReached(DateTimeOffset recordingStartedAt, DateTimeOffset chunkStart)
        {
            var minutes = Math.Max(1, _options.ArchiveMaxRecordingMinutes);
            return chunkStart - recordingStartedAt >= TimeSpan.FromMinutes(minutes);
        }

        private ArchiveBucket Hourly(DateTimeOffset instant)
        {
            var zone = ResolveZone(_settings.ApplicationSnapshot.DefaultTimeZone);
            var offset = zone.GetUtcOffset(instant);
            var local = TimeZoneInfo.ConvertTime(instant, zone);
            var key = $"hour:{local.Year:D4}-{local.Month:D2}-{local.Day:D2}-{local.Hour:D2}@{(int)offset.TotalMinutes}";

            return new ArchiveBucket
            {
                Kind = ArchiveRecordingKind.Hourly,
                Key = key
            };
        }

        private static TimeZoneInfo ResolveZone(string? id)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                return TimeZoneInfo.Utc;
            }

            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id.Trim());
            }
            catch (Exception exception) when (exception is TimeZoneNotFoundException
                or InvalidTimeZoneException)
            {
                return TimeZoneInfo.Utc;
            }
        }
    }
}
