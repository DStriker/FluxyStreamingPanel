namespace Fluxy.Core.Playlists.Enums
{
    /// <summary>
    /// The capability family a playlist catalog format belongs to.
    /// </summary>
    /// <remarks>
    /// A plan-attached subscription gates the <see cref="M3u"/> family on the plan's
    /// <c>SupportsM3u</c> flag and the <see cref="Enigma2"/> family on <c>SupportsEnigma2</c>. A
    /// plan-less subscription offers <see cref="M3u"/> whenever it carries a playlist id and
    /// <see cref="Enigma2"/> only when it also carries an Enigma2 MAC. <c>SupportsMag</c> alone
    /// enables neither family.
    /// </remarks>
    public enum PlaylistFormatFamily
    {
        /// <summary>M3U-family formats, gated by the playlist capability.</summary>
        M3u = 0,

        /// <summary>Enigma2-family formats, gated by the Enigma2 capability.</summary>
        Enigma2 = 1
    }
}
