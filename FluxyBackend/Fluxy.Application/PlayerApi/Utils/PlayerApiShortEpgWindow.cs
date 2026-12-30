using Fluxy.Core.PlayerApi.Rows;

namespace Fluxy.Application.PlayerApi.Utils
{
    /// <summary>
    /// Selects the short-EPG window around the request clock: the latest previous programme, the
    /// current one and the two earliest future ones, ordered by start time then identifier with
    /// no duplicate rows.
    /// </summary>
    public static class PlayerApiShortEpgWindow
    {
        /// <summary>
        /// Builds the short-EPG selection for one channel's programme rows at <paramref name="now"/>.
        /// </summary>
        /// <param name="programmes">Every stored programme row of the channel pair.</param>
        /// <param name="now">The current instant.</param>
        public static IReadOnlyList<PlayerApiProgrammeRow> Select(
            IReadOnlyList<PlayerApiProgrammeRow> programmes,
            DateTimeOffset now)
        {
            if (programmes.Count == 0)
            {
                return [];
            }

            var ordered = programmes
                .OrderBy(programme => programme.StartDate)
                .ThenBy(programme => programme.Id)
                .ToList();

            var previous = ordered
                .Where(programme => programme.EndDate <= now)
                .OrderByDescending(programme => programme.EndDate)
                .ThenByDescending(programme => programme.Id)
                .FirstOrDefault();

            var current = ordered
                .FirstOrDefault(programme => programme.StartDate <= now && now < programme.EndDate);

            var next = ordered
                .Where(programme => programme.StartDate > now)
                .Take(2)
                .ToList();

            var selected = new List<PlayerApiProgrammeRow>(4);
            Add(selected, previous);
            Add(selected, current);

            foreach (var programme in next)
            {
                Add(selected, programme);
            }

            return selected
                .OrderBy(programme => programme.StartDate)
                .ThenBy(programme => programme.Id)
                .ToList();
        }

        private static void Add(List<PlayerApiProgrammeRow> selected, PlayerApiProgrammeRow? row)
        {
            if (row is null || selected.Any(existing => existing.Id == row.Id))
            {
                return;
            }

            selected.Add(row);
        }
    }
}
