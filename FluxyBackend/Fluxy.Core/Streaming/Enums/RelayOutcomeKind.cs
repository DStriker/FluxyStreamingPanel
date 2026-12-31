namespace Fluxy.Core.Streaming.Enums
{
    /// <summary>
    /// The four answers a public stream request can end in.
    /// </summary>
    public enum RelayOutcomeKind
    {
        /// <summary>The neutral refusal envelope, with one failure reason.</summary>
        NotFound = 0,

        /// <summary>A 302 to the first configured source.</summary>
        Redirect = 1,

        /// <summary>Bytes are ready to copy to the client.</summary>
        Stream = 2,

        /// <summary>A valid range the source cannot satisfy, answered as 416.</summary>
        RangeNotSatisfiable = 3,

        /// <summary>The internal relative 302 to a sessionized HLS URL.</summary>
        SessionRedirect = 4
    }
}
