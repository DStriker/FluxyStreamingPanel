using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Rows;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The XMLTV writer: the exact header, root and empty document; ordinal ordering and
    /// deduplication of channels, display names and icons; programme order and UTC formatting;
    /// language attributes; escaping and description newline round-trip; determinism.
    /// </summary>
    public sealed class EpgXmlTvWriterTests
    {
        private const string DefaultServiceName = "Fluxy Streaming panel";
        private static readonly Guid SourceA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        private static readonly Guid SourceB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

        [Fact]
        public void AnEmptyGuideIsAValidEmptyTvDocument()
        {
            var xml = EpgXmlTvWriter.Write([], [], DefaultServiceName);

            Assert.StartsWith(
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n",
                xml);

            var document = Parse(xml);
            Assert.Equal("tv", document.Root!.Name.LocalName);
            Assert.Equal(DefaultServiceName, document.Root.Attribute("generator-info-name")!.Value);
            Assert.Empty(document.Root.Elements());

            const string expected =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n" +
                "<tv generator-info-name=\"Fluxy Streaming panel\" />";

            Assert.StartsWith(expected, xml, StringComparison.Ordinal);

            Assert.Equal(xml, EpgXmlTvWriter.Write([], [], DefaultServiceName));
        }

        [Fact]
        public void CustomServiceNameIsEscapedAndRoundTripsInGeneratorInfoName()
        {
            const string serviceName = "A & B <tag> \"q\" 'apos' Кириллица";

            var xml = EpgXmlTvWriter.Write([], [], serviceName);
            var document = Parse(xml);

            Assert.Equal(serviceName, document.Root!.Attribute("generator-info-name")!.Value);
            Assert.Contains("A &amp; B &lt;tag&gt; &quot;q&quot;", xml, StringComparison.Ordinal);
            Assert.Contains("Кириллица", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<tag>", xml, StringComparison.Ordinal);
        }

        [Fact]
        public void XmlInvalidServiceNameIsSanitizedAndBlankOrInvalidOnlyFallsBack()
        {
            var sanitized = EpgXmlTvWriter.Write([], [], "Panel\u0000\u0001\u000BКириллица");
            Assert.Equal(
                "PanelКириллица",
                Parse(sanitized).Root!.Attribute("generator-info-name")!.Value);

            foreach (var invalid in new[] { null, "", "   ", "\u0000\u000B\t " })
            {
                var xml = EpgXmlTvWriter.Write([], [], invalid);
                var document = Parse(xml);

                Assert.Equal(
                    EpgXmlTvWriter.FallbackGenerator,
                    document.Root!.Attribute("generator-info-name")!.Value);
                Assert.Equal(EpgXmlTvWriter.FallbackGenerator, "Fluxy");
            }
        }

        [Fact]
        public void ChannelsAndProgrammesAreWrittenInTheGoldenForm()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceB, "ch-b", "Zeta", "https://img.test/z.png"),
                Row(SourceA, "ch-b", "Alpha", "https://img.test/a.png"),
                Row(SourceA, "ch-a", "   ", null)
            };

            var programmes = new List<EpgData>
            {
                Programme("ch-b", "2026-01-01T10:00:00Z", "2026-01-01T11:00:00Z", "B & <C>", "en", "Line one\nLine two"),
                Programme("ch-a", "2026-01-01T09:00:00Z", "2026-01-01T10:00:00Z", "Plain", null, null)
            };

            var xml = EpgXmlTvWriter.Write(rows, programmes, DefaultServiceName);

            const string expected =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n" +
                "<tv generator-info-name=\"Fluxy Streaming panel\">\n" +
                "  <channel id=\"ch-a\">\n" +
                "    <display-name>ch-a</display-name>\n" +
                "  </channel>\n" +
                "  <channel id=\"ch-b\">\n" +
                "    <display-name>Alpha</display-name>\n" +
                "    <display-name>Zeta</display-name>\n" +
                "    <icon src=\"https://img.test/a.png\" />\n" +
                "  </channel>\n" +
                "  <programme start=\"20260101090000 +0000\" stop=\"20260101100000 +0000\" channel=\"ch-a\">\n" +
                "    <title>Plain</title>\n" +
                "  </programme>\n" +
                "  <programme start=\"20260101100000 +0000\" stop=\"20260101110000 +0000\" channel=\"ch-b\">\n" +
                "    <title lang=\"en\">B &amp; &lt;C&gt;</title>\n" +
                "    <desc lang=\"en\">Line one&#xA;Line two</desc>\n" +
                "  </programme>\n" +
                "</tv>";

            Assert.Equal(expected, xml);
            Assert.Equal(xml, EpgXmlTvWriter.Write(rows, programmes, DefaultServiceName));
        }

        [Fact]
        public void ChannelsAreDedupedByKeyAcrossSourcesAndMerged()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "shared", "Alpha", "https://img.test/z.png"),
                Row(SourceB, "shared", "Beta", "https://img.test/a.png"),
                Row(SourceB, "shared", "Alpha", "https://img.test/m.png")
            };

            var xml = EpgXmlTvWriter.Write(rows, [], DefaultServiceName);
            var document = Parse(xml);

            var channel = Assert.Single(document.Root!.Elements("channel"));
            Assert.Equal("shared", channel.Attribute("id")!.Value);

            Assert.Equal(
                ["Alpha", "Beta"],
                channel.Elements("display-name").Select(element => element.Value).ToList());

            var icon = Assert.Single(channel.Elements("icon"));
            Assert.Equal("https://img.test/a.png", icon.Attribute("src")!.Value);
        }

        [Fact]
        public void ProgrammesOrderByChannelThenUtcStartThenRowId()
        {
            var firstId = Guid.Parse("00000000-0000-0000-0000-000000000001");
            var secondId = Guid.Parse("00000000-0000-0000-0000-000000000002");

            var programmeLaterChannel = Programme(
                "b-channel",
                "2026-01-01T08:00:00Z",
                "2026-01-01T09:00:00Z",
                "Later channel",
                null,
                null);

            var sameInstantEarlierId = Programme(
                "a-channel",
                "2026-01-01T12:00:00+02:00",
                "2026-01-01T13:00:00+02:00",
                "Earlier timestamp id",
                null,
                null) with { Id = firstId };

            var sameInstantLaterId = sameInstantEarlierId with
            {
                Id = secondId,
                Title = "Later timestamp id"
            };

            var earlierStart = Programme(
                "a-channel",
                "2026-01-01T09:00:00Z",
                "2026-01-01T10:00:00Z",
                "Earlier start",
                null,
                null);

            var xml = EpgXmlTvWriter.Write(
                [Row(SourceA, "a-channel", "A", null), Row(SourceA, "b-channel", "B", null)],
                [programmeLaterChannel, sameInstantLaterId, earlierStart, sameInstantEarlierId],
                DefaultServiceName);

            var document = Parse(xml);
            var programmes = document.Root!.Elements("programme").ToList();

            Assert.Equal(
                ["Earlier start", "Earlier timestamp id", "Later timestamp id", "Later channel"],
                programmes.Select(programme => programme.Element("title")!.Value).ToList());

            Assert.Equal(
                "20260101100000 +0000",
                programmes[1].Attribute("start")!.Value);

            Assert.Equal("a-channel", programmes[0].Attribute("channel")!.Value);
            Assert.Equal("b-channel", programmes[3].Attribute("channel")!.Value);
        }

        [Fact]
        public void ValuesAreEscapedAndRoundTripThroughXmlParsing()
        {
            var title = "A & B <C> \"D\" 'E'";
            var description = "Line <one> & \"two\" 'three'\nLine four";
            var displayName = "Name & <tag> \"q\" 'apos'";
            var logo = "https://img.test/a.png?x=1&y=2";

            var xml = EpgXmlTvWriter.Write(
                [Row(SourceA, "ch", displayName, logo)],
                [Programme("ch", "2026-01-01T00:00:00Z", "2026-01-01T01:00:00Z", title, "en-GB", description)],
                DefaultServiceName);

            var document = Parse(xml);
            var channel = Assert.Single(document.Root!.Elements("channel"));
            Assert.Equal(displayName, channel.Element("display-name")!.Value);
            Assert.Equal(logo, channel.Element("icon")!.Attribute("src")!.Value);

            var programme = Assert.Single(document.Root!.Elements("programme"));
            Assert.Equal(title, programme.Element("title")!.Value);
            Assert.Equal(description, programme.Element("desc")!.Value);
            Assert.Equal("en-GB", programme.Element("title")!.Attribute("lang")!.Value);
            Assert.Equal("en-GB", programme.Element("desc")!.Attribute("lang")!.Value);

            Assert.DoesNotContain("<C>", xml);
            Assert.DoesNotContain("<tag>", xml);
        }

        [Fact]
        public void AProgrammeWithoutDescriptionHasNoDescAndNoLanguageAttributesWhenLanguageIsNull()
        {
            var xml = EpgXmlTvWriter.Write(
                [Row(SourceA, "ch", "Channel", null)],
                [Programme("ch", "2026-01-01T00:00:00Z", "2026-01-01T01:00:00Z", "Show", null, null)],
                DefaultServiceName);

            var document = Parse(xml);
            var title = Assert.Single(document.Root!.Elements("programme").Elements("title"));

            Assert.Null(title.Attribute("lang"));
            Assert.Empty(document.Root!.Elements("programme").Elements("desc"));
        }

        [Fact]
        public void AChannelWithNoProgrammesStillAppears()
        {
            var xml = EpgXmlTvWriter.Write(
                [Row(SourceA, "ch-empty", "Empty channel", null)],
                [],
                DefaultServiceName);
            var document = Parse(xml);

            var channel = Assert.Single(document.Root!.Elements("channel"));
            Assert.Equal("ch-empty", channel.Attribute("id")!.Value);
            Assert.Equal("Empty channel", channel.Element("display-name")!.Value);
            Assert.Empty(document.Root!.Elements("programme"));
        }

        [Fact]
        public void XmlInvalidChannelMetadataIsSanitizedWithADeterministicFallbackChannelId()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "bad\u0001key", "Bad\u0002Name", "https://img.test/a\u0003.png"),
                Row(SourceA, "\u0000\u000B", "\u000E", "\u000F")
            };

            var xml = EpgXmlTvWriter.Write(rows, [], DefaultServiceName);
            var document = Parse(xml);

            var channels = document.Root!.Elements("channel").ToList();
            Assert.Equal(2, channels.Count);

            var sanitized = channels.Single(channel => channel.Attribute("id")!.Value == "badkey");
            Assert.Equal("BadName", sanitized.Element("display-name")!.Value);
            Assert.Equal("https://img.test/a.png", sanitized.Element("icon")!.Attribute("src")!.Value);

            var fallback = channels.Single(channel => channel.Attribute("id")!.Value != "badkey");
            Assert.StartsWith("channel-", fallback.Attribute("id")!.Value);
            Assert.Equal(fallback.Attribute("id")!.Value, fallback.Element("display-name")!.Value);
            Assert.Empty(fallback.Elements("icon"));

            Assert.DoesNotContain('\u0000', xml);
            Assert.DoesNotContain('\u0001', xml);
            Assert.DoesNotContain('\u0002', xml);
            Assert.DoesNotContain('\u0003', xml);
            Assert.DoesNotContain('\u000B', xml);
            Assert.DoesNotContain('\u000E', xml);
            Assert.DoesNotContain('\u000F', xml);

            Assert.Equal(xml, EpgXmlTvWriter.Write(rows, [], DefaultServiceName));
        }

        private static EpgGuideChannelRow Row(
            Guid sourceId,
            string channelKey,
            string streamName,
            string? logoUrl)
            => new()
            {
                SourceId = sourceId,
                ChannelKey = channelKey,
                StreamName = streamName,
                LogoUrl = logoUrl,
                SourceLastEpgUpdatedAt = null
            };

        private static EpgData Programme(
            string channelId,
            string start,
            string stop,
            string title,
            string? language,
            string? description)
            => new()
            {
                Id = Guid.NewGuid(),
                SourceId = SourceA,
                ChannelId = channelId,
                Title = title,
                Language = language,
                StartDate = DateTimeOffset.Parse(
                    start,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
                EndDate = DateTimeOffset.Parse(
                    stop,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal),
                Description = description
            };

        private static XDocument Parse(string xml)
        {
            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Ignore,
                XmlResolver = null
            };

            using var reader = XmlReader.Create(new StringReader(xml), settings);

            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
    }
}
