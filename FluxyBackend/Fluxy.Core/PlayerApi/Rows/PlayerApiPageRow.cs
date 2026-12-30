namespace Fluxy.Core.PlayerApi.Rows
{
    /// <summary>
    /// One repository page: the rows of the requested page and the filtered count before paging.
    /// </summary>
    /// <typeparam name="T">Row shape of the list.</typeparam>
    public sealed record PlayerApiPageRow<T>
    {
        /// <summary>Rows of the requested page.</summary>
        public required IReadOnlyList<T> Items { get; init; }

        /// <summary>Filtered count before paging.</summary>
        public required int Total { get; init; }
    }
}
