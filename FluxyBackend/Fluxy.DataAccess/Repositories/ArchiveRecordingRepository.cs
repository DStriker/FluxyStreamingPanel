using Fluxy.Core.Archive.Models;
using Fluxy.Core.Archive.Repositories;
using Fluxy.DataAccess.Context;
using Fluxy.DataAccess.Entities;
using Microsoft.EntityFrameworkCore;

namespace Fluxy.DataAccess.Repositories
{
    /// <summary>
    /// EF Core implementation of <see cref="IArchiveRecordingRepository"/>.
    /// </summary>
    /// <remarks>
    /// Reads are untracked and shaped for the coverage, recovery and retention probes.
    /// Finalization stages the change on the tracked row for the caller's unit of work; deletes
    /// are immediate cleanup statements that cannot be rolled back.
    /// </remarks>
    internal sealed class ArchiveRecordingRepository : IArchiveRecordingRepository
    {
        private readonly FluxyDbContext _context;

        /// <summary>
        /// Initializes a new instance of the <see cref="ArchiveRecordingRepository"/> class.
        /// </summary>
        /// <param name="context">Context the archive rows are read and staged in.</param>
        public ArchiveRecordingRepository(FluxyDbContext context)
        {
            _context = context;
        }

        /// <inheritdoc />
        public async Task AddAsync(
            ArchiveRecording recording,
            CancellationToken cancellationToken = default)
        {
            var entity = new ArchiveRecordingEntity(recording.Id);
            entity.FromModel(recording);
            await _context.ArchiveRecordings.AddAsync(entity, cancellationToken);
        }

        /// <inheritdoc />
        public async Task<bool> FinalizeAsync(
            Guid id,
            DateTimeOffset endedAt,
            long sizeBytes,
            CancellationToken cancellationToken = default)
        {
            var entity = await _context.ArchiveRecordings.FindAsync([id], cancellationToken);

            if (entity is null || entity.EndedAt is not null)
            {
                return false;
            }

            entity.EndedAt = endedAt;
            entity.SizeBytes = sizeBytes;
            return true;
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ArchiveRecording>> ListCompletedOverlappingAsync(
            Guid streamId,
            DateTimeOffset start,
            DateTimeOffset end,
            CancellationToken cancellationToken = default)
        {
            var rows = await _context.ArchiveRecordings
                .AsNoTracking()
                .Where(recording =>
                    recording.StreamId == streamId
                    && recording.EndedAt != null
                    && recording.StartedAt < end
                    && recording.EndedAt > start)
                .OrderBy(recording => recording.StartedAt)
                .ThenBy(recording => recording.Id)
                .ToListAsync(cancellationToken);

            return rows.Select(row => row.ToModel()).ToList();
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ArchiveRecording>> ListActiveAsync(
            CancellationToken cancellationToken = default)
        {
            var rows = await _context.ArchiveRecordings
                .AsNoTracking()
                .Where(recording => recording.EndedAt == null)
                .OrderBy(recording => recording.StreamId)
                .ThenBy(recording => recording.StartedAt)
                .ThenBy(recording => recording.Id)
                .ToListAsync(cancellationToken);

            return rows.Select(row => row.ToModel()).ToList();
        }

        /// <inheritdoc />
        public async Task<IReadOnlyList<ArchiveRecording>> ListAllAsync(
            CancellationToken cancellationToken = default)
        {
            var rows = await _context.ArchiveRecordings
                .AsNoTracking()
                .OrderBy(recording => recording.StreamId)
                .ThenBy(recording => recording.StartedAt)
                .ThenBy(recording => recording.Id)
                .ToListAsync(cancellationToken);

            return rows.Select(row => row.ToModel()).ToList();
        }

        /// <inheritdoc />
        public async Task<IReadOnlySet<Guid>> ListReferencedIdsAsync(
            Guid streamId,
            CancellationToken cancellationToken = default)
        {
            var ids = await _context.ArchiveRecordings
                .AsNoTracking()
                .Where(recording => recording.StreamId == streamId)
                .Select(recording => recording.Id)
                .ToListAsync(cancellationToken);

            return ids.ToHashSet();
        }

        /// <inheritdoc />
        public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
            => await _context.ArchiveRecordings
                .Where(recording => recording.Id == id)
                .ExecuteDeleteAsync(cancellationToken) > 0;

        /// <inheritdoc />
        public Task<int> DeleteForStreamAsync(
            Guid streamId,
            bool completedOnly,
            CancellationToken cancellationToken = default)
        {
            var query = _context.ArchiveRecordings.Where(recording => recording.StreamId == streamId);

            if (completedOnly)
            {
                query = query.Where(recording => recording.EndedAt != null);
            }

            return query.ExecuteDeleteAsync(cancellationToken);
        }
    }
}
