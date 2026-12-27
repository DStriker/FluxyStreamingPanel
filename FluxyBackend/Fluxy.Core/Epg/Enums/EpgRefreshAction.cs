namespace Fluxy.Core.Epg.Enums
{
    /// <summary>
    /// How one manual guide refresh request ended.
    /// </summary>
    /// <remarks>
    /// The service knows only these two words. Which one is a 200 carrying the counts and the
    /// safe per-source failure list and which one is the 409 refusal is the transport's answer.
    /// </remarks>
    public enum EpgRefreshAction
    {
        /// <summary>The sweep ran and answered its summary.</summary>
        Completed,

        /// <summary>
        /// Another sweep - scheduled or manual - already holds the shared sweep gate, so this
        /// request did not start a second one.
        /// </summary>
        InProgress
    }
}
