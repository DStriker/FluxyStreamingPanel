namespace Fluxy.Core.Streaming.Enums
{
    /// <summary>
    /// Whether a syntactically valid single byte range can be satisfied against a length.
    /// </summary>
    public enum ByteRangeStatus
    {
        /// <summary>The range resolves to an inclusive slice of the source.</summary>
        Satisfiable = 1,

        /// <summary>The range starts beyond the source or has an invalid suffix.</summary>
        Unsatisfiable = 2
    }
}
