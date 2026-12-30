using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Fluxy.Application.Epg.Services;
using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Models;
using Fluxy.Core.Epg.Rows;
using Fluxy.Core.Epg.Utils;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The XMLTV writer: the exact header, root and empty document; hashed channel ids keyed by
    /// exact source-and-channel pairs, display-name/icon deduplication; programme order and UTC
    /// formatting; language attributes; escaping and description newline round-trip; determinism.
    /// </summary>
    public sealed class EpgXmlTvWriterTests
    {
        private const string DefaultServiceName = "Fluxy Streaming panel";
        private static readonly EpgChannelIdResolver Resolver = new();
        private static readonly Guid SourceA = Guid.Parse("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa");
        private static string Write(
            IReadOnlyList<EpgGuideChannelRow> rows,
            IReadOnlyList<EpgData> programmes,
            string? serviceName)
            => EpgXmlTvWriter.Write(rows, programmes, serviceName, Resolver);

        private static readonly Guid SourceB = Guid.Parse("bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb");

        [Fact]
        public void AnEmptyGuideIsAValidEmptyTvDocument()
        {
            var xml = Write([], [], DefaultServiceName);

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

            Assert.Equal(xml, Write([], [], DefaultServiceName));
        }

        [Fact]
        public void CustomServiceNameIsEscapedAndRoundTripsInGeneratorInfoName()
        {
            const string serviceName = "A & B <tag> \"q\" 'apos' Кириллица";

            var xml = Write([], [], serviceName);
            var document = Parse(xml);

            Assert.Equal(serviceName, document.Root!.Attribute("generator-info-name")!.Value);
            Assert.Contains("A &amp; B &lt;tag&gt; &quot;q&quot;", xml, StringComparison.Ordinal);
            Assert.Contains("Кириллица", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("<tag>", xml, StringComparison.Ordinal);
        }

        [Fact]
        public void XmlInvalidServiceNameIsSanitizedAndBlankOrInvalidOnlyFallsBack()
        {
            var sanitized = Write([], [], "Panel\u0000\u0001\u000BКириллица");
            Assert.Equal(
                "PanelКириллица",
                Parse(sanitized).Root!.Attribute("generator-info-name")!.Value);

            foreach (var invalid in new[] { null, "", "   ", "\u0000\u000B\t " })
            {
                var xml = Write([], [], invalid);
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
                Programme("ch-b", "2026-01-01T10:00:00Z", "2026-01-01T11:00:00Z", "B & <C>", "en", "Line one\nLine two", SourceB),
                Programme("ch-a", "2026-01-01T09:00:00Z", "2026-01-01T10:00:00Z", "Plain", null, null)
            };

            var xml = Write(rows, programmes, DefaultServiceName);

            var idAChA = EpgChannelId.For(SourceA, "ch-a");
            var idAChB = EpgChannelId.For(SourceA, "ch-b");
            var idBChB = EpgChannelId.For(SourceB, "ch-b");

            var expected =
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" +
                "<!DOCTYPE tv SYSTEM \"xmltv.dtd\">\n" +
                "<tv generator-info-name=\"Fluxy Streaming panel\">\n" +
                $"  <channel id=\"{idAChA}\">\n" +
                $"    <display-name>{idAChA}</display-name>\n" +
                "  </channel>\n" +
                $"  <channel id=\"{idAChB}\">\n" +
                "    <display-name>Alpha</display-name>\n" +
                "    <icon src=\"https://img.test/a.png\" />\n" +
                "  </channel>\n" +
                $"  <channel id=\"{idBChB}\">\n" +
                "    <display-name>Zeta</display-name>\n" +
                "    <icon src=\"https://img.test/z.png\" />\n" +
                "  </channel>\n" +
                $"  <programme start=\"20260101090000 +0000\" stop=\"20260101100000 +0000\" channel=\"{idAChA}\">\n" +
                "    <title>Plain</title>\n" +
                "  </programme>\n" +
                $"  <programme start=\"20260101100000 +0000\" stop=\"20260101110000 +0000\" channel=\"{idBChB}\">\n" +
                "    <title lang=\"en\">B &amp; &lt;C&gt;</title>\n" +
                "    <desc lang=\"en\">Line one&#xA;Line two</desc>\n" +
                "  </programme>\n" +
                "</tv>";

            Assert.Equal(expected, xml);
            Assert.Equal(xml, Write(rows, programmes, DefaultServiceName));
        }

        [Fact]
        public void SameKeyAcrossSourcesEmitsSeparateChannelsWhileSamePairMergesStreams()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "shared", "Alpha", "https://img.test/z.png"),
                Row(SourceB, "shared", "Beta", "https://img.test/a.png"),
                Row(SourceA, "shared", "Gamma", "https://img.test/m.png")
            };

            var xml = Write(
                rows,
                [
                    Programme("shared", "2026-01-01T08:00:00Z", "2026-01-01T09:00:00Z", "A show", null, null, SourceA),
                    Programme("shared", "2026-01-01T09:00:00Z", "2026-01-01T10:00:00Z", "B show", null, null, SourceB)
                ],
                DefaultServiceName);
            var document = Parse(xml);

            var idA = EpgChannelId.For(SourceA, "shared");
            var idB = EpgChannelId.For(SourceB, "shared");
            Assert.NotEqual(idA, idB);

            var channels = document.Root!.Elements("channel").ToList();
            Assert.Equal(2, channels.Count);
            Assert.Equal(
                new[] { idA, idB }.OrderBy(value => value, StringComparer.Ordinal).ToArray(),
                channels.Select(channel => channel.Attribute("id")!.Value).ToArray());
            Assert.DoesNotContain("id=\"shared\"", xml);

            var channelA = channels.Single(channel => channel.Attribute("id")!.Value == idA);
            Assert.Equal(
                ["Alpha", "Gamma"],
                channelA.Elements("display-name").Select(element => element.Value).ToArray());
            Assert.Equal("https://img.test/m.png", Assert.Single(channelA.Elements("icon")).Attribute("src")!.Value);

            var channelB = channels.Single(channel => channel.Attribute("id")!.Value == idB);
            Assert.Equal("Beta", Assert.Single(channelB.Elements("display-name")).Value);
            Assert.Equal("https://img.test/a.png", Assert.Single(channelB.Elements("icon")).Attribute("src")!.Value);

            var programmes = document.Root!.Elements("programme").ToList();
            Assert.Equal(
                idA,
                programmes.Single(programme => programme.Element("title")!.Value == "A show")
                    .Attribute("channel")!.Value);
            Assert.Equal(
                idB,
                programmes.Single(programme => programme.Element("title")!.Value == "B show")
                    .Attribute("channel")!.Value);
        }

        [Fact]
        public void UnmatchedProgrammeStillUsesItsHashedChannelReferenceWithoutAddingAChannel()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "ch-one", "One", null)
            };
            var matched = Programme(
                "ch-one",
                "2026-01-01T08:00:00Z",
                "2026-01-01T09:00:00Z",
                "Matched",
                null,
                null,
                SourceA);
            var orphan = Programme(
                "orphan",
                "2026-01-01T09:00:00Z",
                "2026-01-01T10:00:00Z",
                "Orphan",
                null,
                null,
                SourceB);
            var matchedId = EpgChannelId.For(SourceA, "ch-one");
            var orphanId = EpgChannelId.For(SourceB, "orphan");

            var xml = Write(rows, [matched, orphan], DefaultServiceName);
            var document = Parse(xml);

            var channel = Assert.Single(document.Root!.Elements("channel"));
            Assert.Equal(matchedId, channel.Attribute("id")!.Value);

            var programmes = document.Root!.Elements("programme").ToList();
            Assert.Equal(2, programmes.Count);
            Assert.Equal(
                matchedId,
                programmes.Single(programme => programme.Element("title")!.Value == "Matched")
                    .Attribute("channel")!.Value);
            Assert.Equal(
                orphanId,
                programmes.Single(programme => programme.Element("title")!.Value == "Orphan")
                    .Attribute("channel")!.Value);
            Assert.DoesNotContain($"<channel id=\"{orphanId}\">", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"orphan\"", xml, StringComparison.Ordinal);

            Assert.Equal(xml, Write(rows, [matched, orphan], DefaultServiceName));
        }

        [Fact]
        public void ProgrammePairLookupIsExactOrdinalAndCaseSensitiveOnMiss()
        {
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, "Ch", "Upper", null)
            };
            var matched = Programme(
                "Ch",
                "2026-01-01T08:00:00Z",
                "2026-01-01T09:00:00Z",
                "Matched case",
                null,
                null,
                SourceA);
            var caseMiss = Programme(
                "ch",
                "2026-01-01T10:00:00Z",
                "2026-01-01T11:00:00Z",
                "Case miss",
                null,
                null,
                SourceA);
            var upperId = EpgChannelId.For(SourceA, "Ch");
            var lowerId = EpgChannelId.For(SourceA, "ch");
            Assert.NotEqual(upperId, lowerId);

            var xml = Write(rows, [matched, caseMiss], DefaultServiceName);
            var document = Parse(xml);

            var channel = Assert.Single(document.Root!.Elements("channel"));
            Assert.Equal(upperId, channel.Attribute("id")!.Value);

            var expected = new[]
                {
                    (Programme: matched, ChannelId: upperId),
                    (Programme: caseMiss, ChannelId: lowerId)
                }
                .OrderBy(item => item.ChannelId, StringComparer.Ordinal)
                .ThenBy(item => item.Programme.StartDate.UtcDateTime)
                .ThenBy(item => item.Programme.Id)
                .ToList();

            var programmes = document.Root!.Elements("programme").ToList();
            Assert.Equal(
                expected.Select(item => item.Programme.Title).ToList(),
                programmes.Select(programme => programme.Element("title")!.Value).ToList());
            Assert.Equal(
                expected.Select(item => item.ChannelId).ToList(),
                programmes.Select(programme => programme.Attribute("channel")!.Value).ToList());
            Assert.Equal(
                lowerId,
                programmes.Single(programme => programme.Element("title")!.Value == "Case miss")
                    .Attribute("channel")!.Value);
            Assert.DoesNotContain($"<channel id=\"{lowerId}\">", xml, StringComparison.Ordinal);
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

            var xml = Write(
                [Row(SourceA, "a-channel", "A", null), Row(SourceA, "b-channel", "B", null)],
                [programmeLaterChannel, sameInstantLaterId, earlierStart, sameInstantEarlierId],
                DefaultServiceName);

            var idA = EpgChannelId.For(SourceA, "a-channel");
            var idB = EpgChannelId.For(SourceA, "b-channel");
            var expected = new[]
                {
                    (Programme: programmeLaterChannel, ChannelId: idB),
                    (Programme: sameInstantLaterId, ChannelId: idA),
                    (Programme: earlierStart, ChannelId: idA),
                    (Programme: sameInstantEarlierId, ChannelId: idA)
                }
                .OrderBy(item => item.ChannelId, StringComparer.Ordinal)
                .ThenBy(item => item.Programme.StartDate.UtcDateTime)
                .ThenBy(item => item.Programme.Id)
                .ToList();

            var document = Parse(xml);
            var programmes = document.Root!.Elements("programme").ToList();

            Assert.Equal(
                expected.Select(item => item.Programme.Title).ToList(),
                programmes.Select(programme => programme.Element("title")!.Value).ToList());

            Assert.Equal(
                expected.Select(item => item.ChannelId).ToList(),
                programmes.Select(programme => programme.Attribute("channel")!.Value).ToList());

            var earlierTimestamp = programmes.Single(
                programme => programme.Element("title")!.Value == "Earlier timestamp id");
            Assert.Equal("20260101100000 +0000", earlierTimestamp.Attribute("start")!.Value);
        }

        [Fact]
        public void ValuesAreEscapedAndRoundTripThroughXmlParsing()
        {
            var title = "A & B <C> \"D\" 'E'";
            var description = "Line <one> & \"two\" 'three'\nLine four";
            var displayName = "Name & <tag> \"q\" 'apos'";
            var logo = "https://img.test/a.png?x=1&y=2";

            var xml = Write(
                [Row(SourceA, "ch", displayName, logo)],
                [Programme("ch", "2026-01-01T00:00:00Z", "2026-01-01T01:00:00Z", title, "en-GB", description)],
                DefaultServiceName);

            var document = Parse(xml);
            var channel = Assert.Single(document.Root!.Elements("channel"));
            Assert.Equal(EpgChannelId.For(SourceA, "ch"), channel.Attribute("id")!.Value);
            Assert.Equal(displayName, channel.Element("display-name")!.Value);
            Assert.Equal(logo, channel.Element("icon")!.Attribute("src")!.Value);

            var programme = Assert.Single(document.Root!.Elements("programme"));
            Assert.Equal(EpgChannelId.For(SourceA, "ch"), programme.Attribute("channel")!.Value);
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
            var xml = Write(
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
            var xml = Write(
                [Row(SourceA, "ch-empty", "Empty channel", null)],
                [],
                DefaultServiceName);
            var document = Parse(xml);

            var channel = Assert.Single(document.Root!.Elements("channel"));
            Assert.Equal(EpgChannelId.For(SourceA, "ch-empty"), channel.Attribute("id")!.Value);
            Assert.Equal("Empty channel", channel.Element("display-name")!.Value);
            Assert.Empty(document.Root!.Elements("programme"));
        }

        [Fact]
        public void XmlInvalidRawKeysStillHashToValidIdsAndMetadataIsSanitized()
        {
            const string firstRawKey = "bad\u0001key";
            const string secondRawKey = "\u0000\u000B";
            var rows = new List<EpgGuideChannelRow>
            {
                Row(SourceA, firstRawKey, "Bad\u0002Name", "https://img.test/a\u0003.png"),
                Row(SourceA, secondRawKey, "\u000E", "\u000F")
            };

            var firstExpectedId = EpgChannelId.For(SourceA, firstRawKey);
            var secondExpectedId = EpgChannelId.For(SourceA, secondRawKey);
            Assert.NotEqual(firstExpectedId, secondExpectedId);

            var xml = Write(rows, [], DefaultServiceName);
            var document = Parse(xml);

            var channels = document.Root!.Elements("channel").ToList();
            Assert.Equal(2, channels.Count);

            var sanitized = channels.Single(channel => channel.Attribute("id")!.Value == firstExpectedId);
            Assert.Equal("BadName", sanitized.Element("display-name")!.Value);
            Assert.Equal("https://img.test/a.png", sanitized.Element("icon")!.Attribute("src")!.Value);

            var fallback = channels.Single(channel => channel.Attribute("id")!.Value == secondExpectedId);
            Assert.Equal(secondExpectedId, fallback.Element("display-name")!.Value);
            Assert.Empty(fallback.Elements("icon"));

            Assert.All(channels, channel =>
            {
                Assert.Matches("^epg-[0-9a-f]{32}$", channel.Attribute("id")!.Value);
            });
            Assert.DoesNotContain("badkey", xml, StringComparison.Ordinal);
            Assert.DoesNotContain("id=\"channel-", xml, StringComparison.Ordinal);

            Assert.DoesNotContain('\u0000', xml);
            Assert.DoesNotContain('\u0001', xml);
            Assert.DoesNotContain('\u0002', xml);
            Assert.DoesNotContain('\u0003', xml);
            Assert.DoesNotContain('\u000B', xml);
            Assert.DoesNotContain('\u000E', xml);
            Assert.DoesNotContain('\u000F', xml);

            Assert.Equal(xml, Write(rows, [], DefaultServiceName));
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
            string? description,
            Guid? sourceId = null)
            => new()
            {
                Id = Guid.NewGuid(),
                SourceId = sourceId ?? SourceA,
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

