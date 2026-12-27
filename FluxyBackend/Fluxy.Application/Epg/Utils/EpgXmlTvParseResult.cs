using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Models;

namespace Fluxy.Application.Epg.Utils
{
    /// <summary>
    /// The outcome of parsing one decoded guide document: the valid programme rows kept for the
    /// allowed channels, how many programme elements were skipped or ignored, or the
    /// whole-source failure category.
    /// </summary>
    /// <remarks>
    /// A failed parse never carries partial rows: malformed XML, an illegal character, a
    /// reference to an undeclared or DTD-declared entity and too many programme elements fail
    /// the whole source, leaving the previously stored snapshot in place. A standard XMLTV
    /// DOCTYPE is accepted and ignored, and its DTD is never processed or expanded. An invalid
    /// individual programme element is skipped and counted instead. A valid-channel programme
    /// outside an optional allowed channel set is ignored and counted separately, without being
    /// validated beyond its channel attribute.
    /// </remarks>
    public sealed record EpgXmlTvParseResult
    {
        /// <summary>Whether the document was parsed to completion.</summary>
        public required bool Succeeded { get; init; }

        /// <summary>Whole-source failure category, or null when the parse succeeded.</summary>
        public EpgRefreshFailure? Failure { get; init; }

        /// <summary>
        /// The valid programme rows kept for the allowed channels (or all valid rows when no
        /// allowed set was supplied); empty when the document carried none.
        /// </summary>
        public required IReadOnlyList<EpgData> Programmes { get; init; }

        /// <summary>
        /// How many programme elements were refused as invalid rows among checked rows,
        /// including blank or overlong channel attributes; ignored rows are not counted.
        /// </summary>
        public required int SkippedCount { get; init; }

        /// <summary>
        /// How many valid-channel programme elements were ignored because their channel is not
        /// in the allowed set; always zero when no allowed set was supplied or the parse failed.
        /// </summary>
        public required int IgnoredCount { get; init; }
    }
}
