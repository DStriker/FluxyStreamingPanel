using Fluxy.Core.Epg.Enums;

namespace Fluxy.Core.Epg.Outcomes
{
    /// <summary>
    /// The outcome of one public guide request: whether it was served, and the XMLTV document
    /// when it was.
    /// </summary>
    public sealed record EpgGuideOutcome
    {
        /// <summary>How the request ended.</summary>
        public required EpgGuideAction Action { get; init; }

        /// <summary>The XMLTV document when <see cref="Action"/> is served, otherwise null.</summary>
        public string? Xml { get; init; }
    }
}
