using System.Globalization;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Enums;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The XMLTV parser: TV root, ignored DOCTYPE with refused entity references/XXE,
    /// first-title/desc rules, value limits, date and offset grammar, row skips, programme
    /// counting and whole-source caps.
    /// </summary>
    public sealed class EpgXmlTvParserTests
    {
        private static readonly Guid SourceId = Guid.Parse("11111111-1111-1111-1111-111111111111");

        [Fact]
        public void EmptyTvSucceedsWithNoRows()
        {
            var empty = Parse("<tv/>");
            Assert.True(empty.Succeeded);
            Assert.Empty(empty.Programmes);
            Assert.Equal(0, empty.SkippedCount);
            Assert.Equal(0, empty.IgnoredCount);

            var pair = Parse("<tv></tv>");
            Assert.True(pair.Succeeded);
            Assert.Empty(pair.Programmes);
            Assert.Equal(0, pair.IgnoredCount);
        }

        [Fact]
        public void RootMustBeTvAndDeclarationsAreAccepted()
        {
            var named = Parse("<?xml version=\"1.0\" encoding=\"UTF-8\"?><tv/>");
            Assert.True(named.Succeeded);

            var wrong = Parse("<guide/>");
            Assert.False(wrong.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, wrong.Failure);
            Assert.Empty(wrong.Programmes);
        }

        [Fact]
        public void MalformedXmlAndTrailingRootFailTheWholeSourceWithoutPartialRows()
        {
            const string validProgramme =
                "<programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
                "<title>Good</title></programme>";

            var truncated = Parse($"<tv>{validProgramme}<programme start=\"20260101000000\"");
            Assert.False(truncated.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, truncated.Failure);
            Assert.Empty(truncated.Programmes);

            var twoRoots = Parse("<tv/><tv/>");
            Assert.False(twoRoots.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, twoRoots.Failure);

            var junk = Parse("not xml");
            Assert.Equal(EpgRefreshFailure.InvalidXml, junk.Failure);
        }

        [Fact]
        public void StandardSystemAndPublicDoctypeAreIgnoredAndDocumentsParse()
        {
            var systemEmpty = Parse(
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n<tv/>");
            Assert.True(systemEmpty.Succeeded);
            Assert.Empty(systemEmpty.Programmes);

            var publicProgramme = Parse(
                "<!DOCTYPE tv PUBLIC \"-//XMLTV//DTD XMLTV//EN\" \"xmltv.dtd\">" +
                "<tv>" + Programme("<title>Public show</title>") + "</tv>");
            Assert.True(publicProgramme.Succeeded);
            Assert.Equal("Public show", Assert.Single(publicProgramme.Programmes).Title);

            var systemProgramme = Parse(
                "<!DOCTYPE tv SYSTEM \"xmltv.dtd\">" +
                "<tv>" + Programme("<title>System show</title>") + "</tv>");
            Assert.True(systemProgramme.Succeeded);
            Assert.Equal("System show", Assert.Single(systemProgramme.Programmes).Title);
        }

        [Theory]
        [InlineData(
            "<!DOCTYPE tv [<!ENTITY xxe SYSTEM \"file:///c:/windows/win.ini\">]>" +
            "<tv><programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
            "<title>&xxe;</title></programme></tv>")]
        [InlineData(
            "<!DOCTYPE tv [<!ENTITY x \"Expanded\">]>" +
            "<tv><programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
            "<title>&x;</title></programme></tv>")]
        [InlineData(
            "<!DOCTYPE tv SYSTEM \"xmltv.dtd\">" +
            "<tv><programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
            "<title>&nbsp;</title></programme></tv>")]
        public void EntityReferencesIncludingDtdDeclaredAndUndeclaredFailTheWholeSource(string xml)
        {
            var result = Parse(xml);

            Assert.False(result.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, result.Failure);
            Assert.Empty(result.Programmes);
        }

        [Fact]
        public void CommentsProcessingInstructionsAndNonProgrammeSubtreesAreIgnored()
        {
            var result = Parse(
                "<tv><!-- comment --><?pi target?><channel id=\"ch\">" +
                "<programme start=\"x\" stop=\"y\" channel=\"ch\"><title>Nested</title></programme>" +
                "</channel>" +
                "<unknown><title>No</title></unknown>" +
                "<programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
                "<extra>ignored</extra><title><?pi inside?>Main</title></programme></tv>");

            Assert.True(result.Succeeded);
            Assert.Equal("Main", Assert.Single(result.Programmes).Title);
            Assert.Equal(0, result.SkippedCount);
        }

        [Fact]
        public void OnlyTheFirstTitleAndFirstDescriptionAreUsed()
        {
            var result = Parse(Programme(
                "<title>First title</title><title>Second title</title>" +
                "<desc>First desc</desc><desc>Second desc</desc>"));

            var row = Assert.Single(result.Programmes);
            Assert.Equal("First title", row.Title);
            Assert.Equal("First desc", row.Description);

            var blankFirst = Parse(Programme(
                "<title>   </title><title>Fallback would be wrong</title>"));

            Assert.True(blankFirst.Succeeded);
            Assert.Empty(blankFirst.Programmes);
            Assert.Equal(1, blankFirst.SkippedCount);
        }

        [Fact]
        public void TitleNewlinesCollapseToSpacesAndTheResultIsTrimmed()
        {
            var result = Parse(Programme(
                "<title>  Line1&#13;&#10;Line2&#13;Line3\nLine4  </title>"));

            Assert.Equal("Line1 Line2 Line3 Line4", Assert.Single(result.Programmes).Title);
        }

        [Fact]
        public void DescriptionIsOuterTrimmedWithInternalNewlinesKeptAndNeverTruncated()
        {
            var longDescription = "start\n" + new string('x', 5000) + "\nend";
            var result = Parse(Programme(
                $"<title>Show</title><desc>\n  {longDescription}  \n</desc>"));

            var row = Assert.Single(result.Programmes);
            Assert.Equal(longDescription, row.Description);

            var empty = Parse(Programme("<title>Show</title><desc>   </desc>"));
            Assert.Null(Assert.Single(empty.Programmes).Description);
        }

        [Fact]
        public void TitleAndChannelAndLanguageLimitsAreEnforced()
        {
            var exact = Parse(Programme(
                $"<title>{new string('t', EpgDataLimits.TitleMaxLength)}</title>",
                channel: new string('c', EpgDataLimits.ChannelIdMaxLength)));
            Assert.Equal(
                new string('t', EpgDataLimits.TitleMaxLength),
                Assert.Single(exact.Programmes).Title);

            var longTitle = Parse(Programme(
                $"<title>{new string('t', EpgDataLimits.TitleMaxLength + 1)}</title>"));
            Assert.Empty(longTitle.Programmes);
            Assert.Equal(1, longTitle.SkippedCount);

            var longChannel = Parse(Programme(
                "<title>Show</title>",
                channel: new string('c', EpgDataLimits.ChannelIdMaxLength + 1)));
            Assert.Empty(longChannel.Programmes);
            Assert.Equal(1, longChannel.SkippedCount);

            var paddedChannel = Parse(Programme("<title>Show</title>", channel: "  ch  "));
            Assert.Equal("ch", Assert.Single(paddedChannel.Programmes).ChannelId);

            var longLanguage = Parse(Programme(
                $"<title lang=\"{new string('l', EpgDataLimits.LanguageMaxLength + 1)}\">Show</title>"));
            Assert.Empty(longLanguage.Programmes);
            Assert.Equal(1, longLanguage.SkippedCount);

            var exactLanguage = Parse(Programme(
                $"<title lang=\"{new string('l', EpgDataLimits.LanguageMaxLength)}\">Show</title>"));
            Assert.Single(exactLanguage.Programmes);
        }

        [Fact]
        public void MissingOrBlankRequiredAttributesSkipTheRow()
        {
            var missingChannel = Parse(
                "<programme start=\"20260101000000\" stop=\"20260101010000\"><title>Show</title></programme>");
            Assert.Empty(missingChannel.Programmes);
            Assert.Equal(1, missingChannel.SkippedCount);

            var blankChannel = Parse(Programme("<title>Show</title>", channel: "   "));
            Assert.Equal(1, blankChannel.SkippedCount);

            var missingStop = Parse(
                "<programme start=\"20260101000000\" channel=\"ch\"><title>Show</title></programme>");
            Assert.Equal(1, missingStop.SkippedCount);

            var missingStart = Parse(
                "<programme stop=\"20260101010000\" channel=\"ch\"><title>Show</title></programme>");
            Assert.Equal(1, missingStart.SkippedCount);

            var missingTitle = Parse(
                "<programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\"></programme>");
            Assert.Equal(1, missingTitle.SkippedCount);

            var emptyProgramme = Parse(
                "<tv><programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\" /></tv>");
            Assert.Equal(1, emptyProgramme.SkippedCount);
        }

        [Fact]
        public void LanguageComesFromTheTitleThenTheDescriptionThenNull()
        {
            var title = Parse(Programme("<title lang=\"  en  \">Show</title><desc lang=\"de\">Desc</desc>"));
            Assert.Equal("en", Assert.Single(title.Programmes).Language);

            var fallback = Parse(Programme(
                "<title lang=\"   \">Show</title><desc lang=\" de \">Desc</desc>"));
            Assert.Equal("de", Assert.Single(fallback.Programmes).Language);

            var none = Parse(Programme("<title>Show</title><desc>Desc</desc>"));
            Assert.Null(Assert.Single(none.Programmes).Language);

            var badDescriptionLanguage = Parse(Programme(
                "<title>Show</title>" +
                $"<desc lang=\"{new string('l', EpgDataLimits.LanguageMaxLength + 1)}\">Desc</desc>"));
            Assert.Empty(badDescriptionLanguage.Programmes);
            Assert.Equal(1, badDescriptionLanguage.SkippedCount);
        }

        [Theory]
        [InlineData("20260101", "2026-01-01T00:00:00Z")]
        [InlineData("2026010112", "2026-01-01T12:00:00Z")]
        [InlineData("202601011230", "2026-01-01T12:30:00Z")]
        [InlineData("20260101123045", "2026-01-01T12:30:45Z")]
        [InlineData("20260101123045+0000", "2026-01-01T12:30:45Z")]
        [InlineData("20260101123045 +0000", "2026-01-01T12:30:45Z")]
        [InlineData("20260101123045+0200", "2026-01-01T10:30:45Z")]
        [InlineData("20260101123045+02:00", "2026-01-01T10:30:45Z")]
        [InlineData("20260101123045-0530", "2026-01-01T18:00:45Z")]
        [InlineData("20260101123045 -05:30", "2026-01-01T18:00:45Z")]
        [InlineData("20260101123045-1400", "2026-01-02T02:30:45Z")]
        public void DatesAcceptPrefixLengthsAndNumericOffsets(string start, string expectedUtc)
        {
            var result = Parse(
                $"<tv><programme start=\"{start}\" stop=\"20260102030000\" channel=\"ch\">" +
                "<title>Show</title></programme></tv>");

            var row = Assert.Single(result.Programmes);
            var expected = DateTimeOffset.Parse(
                expectedUtc,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

            Assert.Equal(expected, row.StartDate.ToUniversalTime());
        }

        [Theory]
        [InlineData("20261301000000")]
        [InlineData("20260132000000")]
        [InlineData("20260230000000")]
        [InlineData("20260101240000")]
        [InlineData("20260101246000")]
        [InlineData("20260101123060")]
        [InlineData("20260101123045+1500")]
        [InlineData("20260101123045-1460")]
        [InlineData("20260101123045+02:0")]
        [InlineData("20260101123045+2:00")]
        [InlineData("20260101123045Z")]
        [InlineData("20260101123045+0200junk")]
        [InlineData("20260101123045+0200 extra")]
        [InlineData("20260101 123045")]
        [InlineData("2026010")]
        [InlineData("202601011")]
        [InlineData("2026010112304")]
        [InlineData("202601011230451")]
        [InlineData("")]
        [InlineData("   ")]
        public void InvalidDateFormsSkipTheRow(string start)
        {
            var result = Parse(
                $"<tv><programme start=\"{start}\" stop=\"20260102030000\" channel=\"ch\">" +
                "<title>Show</title></programme></tv>");

            Assert.True(result.Succeeded);
            Assert.Empty(result.Programmes);
            Assert.Equal(1, result.SkippedCount);
        }

        [Fact]
        public void StartMustBeBeforeStop()
        {
            var equal = Parse(
                "<tv><programme start=\"20260101120000\" stop=\"20260101120000\" channel=\"ch\">" +
                "<title>Show</title></programme></tv>");
            Assert.Equal(1, equal.SkippedCount);

            var reversed = Parse(
                "<tv><programme start=\"20260101130000\" stop=\"20260101120000\" channel=\"ch\">" +
                "<title>Show</title></programme></tv>");
            Assert.Equal(1, reversed.SkippedCount);

            // Same instant expressed in two offsets is still equal and therefore skipped.
            var sameInstant = Parse(
                "<tv><programme start=\"20260101120000+0000\" stop=\"20260101140000+0200\" channel=\"ch\">" +
                "<title>Show</title></programme></tv>");
            Assert.Equal(1, sameInstant.SkippedCount);
        }

        [Fact]
        public void MaxProgrammesCountsValidAndSkippedElementsAndFailsTheWholeSource()
        {
            const string programme = "<programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">";
            const string invalid = "<programme start=\"bad\" stop=\"bad\" channel=\"\"><title>Bad</title></programme>";

            var exactlyAtLimit = Parse(
                $"<tv>{programme}<title>One</title></programme>{invalid}{programme}<title>Three</title></programme></tv>",
                maxProgrammes: 3);

            Assert.True(exactlyAtLimit.Succeeded);
            Assert.Equal(2, exactlyAtLimit.Programmes.Count);
            Assert.Equal(1, exactlyAtLimit.SkippedCount);

            var overLimit = Parse(
                $"<tv>{programme}<title>One</title></programme>{invalid}" +
                $"{programme}<title>Three</title></programme>{programme}<title>Four</title></programme></tv>",
                maxProgrammes: 3);

            Assert.False(overLimit.Succeeded);
            Assert.Equal(EpgRefreshFailure.TooManyProgrammes, overLimit.Failure);
            Assert.Empty(overLimit.Programmes);
        }

        [Fact]
        public void TheCharacterCapAndMalformedProgrammesFailTheWholeSource()
        {
            var xml = "<tv>" + string.Concat(Enumerable.Repeat(
                "<programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"ch\">" +
                "<title>Show</title></programme>", 10)) + "</tv>";

            var capped = EpgXmlTvParser.Parse(xml, SourceId, 1000, maxCharacters: 100);

            Assert.False(capped.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, capped.Failure);
        }

        [Fact]
        public void EveryValidRowGetsANewIdAndTheRequestedSourceId()
        {
            var result = Parse(
                "<tv>" +
                Programme("<title>Same</title>") +
                Programme("<title>Same</title>") +
                "</tv>");

            Assert.Equal(2, result.Programmes.Count);
            Assert.All(result.Programmes, row => Assert.Equal(SourceId, row.SourceId));
            Assert.NotEqual(result.Programmes[0].Id, result.Programmes[1].Id);
            Assert.NotEqual(Guid.Empty, result.Programmes[0].Id);
        }

        [Fact]
        public void NullAllowedSetKeepsTheExistingUnrestrictedParsing()
        {
            var result = Parse(
                "<tv>" +
                Programme("<title>One</title>", channel: "one") +
                Programme("<title>Two</title>", channel: "two") +
                "</tv>");

            Assert.Equal(2, result.Programmes.Count);
            Assert.Equal(0, result.IgnoredCount);
            Assert.Equal(0, result.SkippedCount);
        }

        [Fact]
        public void AllowedSetKeepsTrimmedOrdinalMatchesAndIgnoresOtherValidChannels()
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "ch" };

            var result = Parse(
                "<tv>" +
                Programme("<title>Used</title>", channel: "  ch  ") +
                Programme("<title>Unused</title>", channel: "other") +
                Programme("<title>Case differs</title>", channel: "CH") +
                Programme("<title>Blank</title>", channel: "   ") +
                Programme(
                    "<title>Overlong</title>",
                    channel: new string('c', EpgDataLimits.ChannelIdMaxLength + 1)) +
                "</tv>",
                allowedChannels: allowed);

            Assert.True(result.Succeeded);
            Assert.Equal("Used", Assert.Single(result.Programmes).Title);
            Assert.Equal(2, result.IgnoredCount);
            Assert.Equal(2, result.SkippedCount);
        }

        [Fact]
        public void EmptyAllowedSetIgnoresEveryValidChannelProgramme()
        {
            var empty = new HashSet<string>(StringComparer.Ordinal);

            var result = Parse(
                "<tv>" +
                Programme("<title>One</title>", channel: "one") +
                Programme("<title>Two</title>", channel: "two") +
                Programme("<title>Blank</title>", channel: " ") +
                "</tv>",
                allowedChannels: empty);

            Assert.True(result.Succeeded);
            Assert.Empty(result.Programmes);
            Assert.Equal(2, result.IgnoredCount);
            Assert.Equal(1, result.SkippedCount);
        }

        [Fact]
        public void IgnoredRowsAreNotValidatedBeyondTheChannelAttribute()
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "used" };

            var result = Parse(
                "<tv>" +
                Programme(
                    "<title>   </title>",
                    channel: "unused",
                    start: "bad",
                    stop: "bad") +
                Programme(
                    $"<title>{new string('t', EpgDataLimits.TitleMaxLength + 1)}</title>" +
                    $"<desc lang=\"{new string('l', EpgDataLimits.LanguageMaxLength + 1)}\">Desc</desc>",
                    channel: "unused",
                    start: "20260101130000",
                    stop: "20260101120000") +
                "</tv>",
                allowedChannels: allowed);

            Assert.True(result.Succeeded);
            Assert.Empty(result.Programmes);
            Assert.Equal(2, result.IgnoredCount);
            Assert.Equal(0, result.SkippedCount);
        }

        [Fact]
        public void AnInvalidAllowedRowIsStillSkipped()
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "ch" };

            var result = Parse(
                "<tv>" +
                Programme("<title>   </title>", channel: "ch") +
                Programme("<title>Bad date</title>", channel: "ch", start: "bad") +
                "</tv>",
                allowedChannels: allowed);

            Assert.True(result.Succeeded);
            Assert.Empty(result.Programmes);
            Assert.Equal(0, result.IgnoredCount);
            Assert.Equal(2, result.SkippedCount);
        }

        [Fact]
        public void MaxProgrammesCountsIgnoredRowsTooAndFailsTheWholeSource()
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "used" };
            const string used = "<programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"used\">" +
                "<title>Used</title></programme>";

            var exactlyAtLimit = Parse(
                $"<tv>{Programme("<title>Ignored 1</title>", channel: "unused")}" +
                $"{Programme("<title>Ignored 2</title>", channel: "unused")}</tv>",
                maxProgrammes: 2,
                allowedChannels: allowed);

            Assert.True(exactlyAtLimit.Succeeded);
            Assert.Empty(exactlyAtLimit.Programmes);
            Assert.Equal(2, exactlyAtLimit.IgnoredCount);

            var overLimit = Parse(
                $"<tv>{Programme("<title>Ignored 1</title>", channel: "unused")}" +
                $"{Programme("<title>Ignored 2</title>", channel: "unused")}{used}</tv>",
                maxProgrammes: 2,
                allowedChannels: allowed);

            Assert.False(overLimit.Succeeded);
            Assert.Equal(EpgRefreshFailure.TooManyProgrammes, overLimit.Failure);
            Assert.Empty(overLimit.Programmes);
            Assert.Equal(0, overLimit.SkippedCount);
            Assert.Equal(0, overLimit.IgnoredCount);
        }

        [Theory]
        [InlineData(
            "<tv><programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"unused\">" +
            "<title>Bad &nbsp; entity</title></programme></tv>")]
        [InlineData(
            "<tv><programme start=\"20260101000000\" stop=\"20260101010000\" channel=\"unused\">" +
            "<title>Truncated")]
        public void MalformedOrEntityContentInAnIgnoredSubtreeStillFailsTheWholeSource(string xml)
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal) { "used" };

            var result = Parse(xml, allowedChannels: allowed);

            Assert.False(result.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, result.Failure);
            Assert.Empty(result.Programmes);
            Assert.Equal(0, result.SkippedCount);
            Assert.Equal(0, result.IgnoredCount);
        }

        [Fact]
        public void CharacterCapAppliesToIgnoredProgrammeText()
        {
            var allowed = new HashSet<string>(StringComparer.Ordinal);
            var xml = "<tv>" + string.Concat(Enumerable.Repeat(
                Programme("<title>Ignored show</title>", channel: "unused"), 10)) + "</tv>";

            var capped = EpgXmlTvParser.Parse(xml, SourceId, 1000, maxCharacters: 100, allowed);

            Assert.False(capped.Succeeded);
            Assert.Equal(EpgRefreshFailure.InvalidXml, capped.Failure);
            Assert.Equal(0, capped.IgnoredCount);
        }

        private static string Programme(
            string inner,
            string channel = "ch",
            string start = "20260101000000",
            string stop = "20260101010000")
            => $"<programme start=\"{start}\" stop=\"{stop}\" channel=\"{channel}\">{inner}</programme>";

        private static EpgXmlTvParseResult Parse(
            string body,
            int maxProgrammes = 1000,
            long maxCharacters = 1_000_000,
            IReadOnlySet<string>? allowedChannels = null)
        {
            var xml = body.StartsWith("<programme", StringComparison.Ordinal)
                ? $"<tv>{body}</tv>"
                : body;

            return EpgXmlTvParser.Parse(
                xml,
                SourceId,
                maxProgrammes,
                maxCharacters,
                allowedChannels);
        }
    }
}
