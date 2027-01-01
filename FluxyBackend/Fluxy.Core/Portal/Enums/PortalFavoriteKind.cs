namespace Fluxy.Core.Portal.Enums
{
    /// <summary>
    /// The content family a per-MAC portal favorite belongs to.
    /// </summary>
    /// <remarks>
    /// The numbers are schema (<c>smallint</c>): <c>Itv = 1</c>, <c>Vod = 2</c>, <c>Series = 3</c>.
    /// A member must never be renumbered or inserted in the middle.
    /// </remarks>
    public enum PortalFavoriteKind
    {
        /// <summary>A live television channel (a video stream).</summary>
        Itv = 1,

        /// <summary>An on-demand video item.</summary>
        Vod = 2,

        /// <summary>A series.</summary>
        Series = 3
    }
}
