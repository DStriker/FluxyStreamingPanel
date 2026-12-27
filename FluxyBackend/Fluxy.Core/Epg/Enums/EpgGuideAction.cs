namespace Fluxy.Core.Epg.Enums
{
    /// <summary>
    /// How one request for the public programme guide ended.
    /// </summary>
    /// <remarks>
    /// The service knows only these two words. Which one is a 200 with an XML body and which one
    /// is the neutral 404 is the transport's answer.
    /// </remarks>
    public enum EpgGuideAction
    {
        /// <summary>The playlist is admitted and the guide document was produced.</summary>
        Served,

        /// <summary>
        /// The playlist is malformed, unknown, expired or blocked - one answer for every
        /// refusal so the endpoint cannot be used to tell them apart.
        /// </summary>
        NotFound
    }
}
