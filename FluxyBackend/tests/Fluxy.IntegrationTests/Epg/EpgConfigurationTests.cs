using System.Net;
using Fluxy.Core.Epg.Options;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Fluxy.IntegrationTests.Epg
{
    /// <summary>
    /// The <c>Epg</c> configuration section as the host binds and validates it: the shipped
    /// defaults start, and every invalid value stops the boot with a message naming the setting.
    /// </summary>
    public sealed class EpgConfigurationTests : IntegrationTestBase
    {
        public EpgConfigurationTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task TheShippedSectionBindsWithItsDefaultsAndTheHostStarts()
        {
            var options = Fixture.Factory.Services.GetRequiredService<IOptions<EpgOptions>>().Value;

            Assert.False(options.Enabled);
            Assert.Equal("03:00", options.RefreshTime);
            Assert.Null(options.RefreshInterval);
            Assert.Equal(60, options.TickSeconds);
            Assert.Equal("UTC", options.TimeZone);
            Assert.Equal(300, options.RequestTimeoutSeconds);
            Assert.Equal(26_214_400, options.MaxDownloadBytes);
            Assert.Equal(536_870_912, options.MaxDecompressedBytes);
            Assert.Equal(1_000_000, options.MaxProgrammesPerSource);
            Assert.Equal(3600, options.GuideCacheTtlSeconds);

            using var response = await Client.GetAsync(
                "/auth/public-settings",
                TestContext.Current.CancellationToken);

            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        [Theory]
        [InlineData("Epg:TickSeconds", "0", "Epg:TickSeconds")]
        [InlineData("Epg:RequestTimeoutSeconds", "0", "Epg:RequestTimeoutSeconds")]
        [InlineData("Epg:MaxDownloadBytes", "0", "Epg:MaxDownloadBytes")]
        [InlineData("Epg:MaxDecompressedBytes", "0", "Epg:MaxDecompressedBytes")]
        [InlineData("Epg:MaxProgrammesPerSource", "0", "Epg:MaxProgrammesPerSource")]
        [InlineData("Epg:GuideCacheTtlSeconds", "0", "Epg:GuideCacheTtlSeconds")]
        [InlineData("Epg:TimeZone", "Not/AZone", "Epg:TimeZone")]
        [InlineData("Epg:RefreshTime", "24:00", "Epg:RefreshTime")]
        public void AnInvalidSettingStopsTheHostAndNamesTheSetting(
            string key,
            string value,
            string expectedName)
        {
            var failure = StartFailure(new Dictionary<string, string?> { [key] = value });

            Assert.Contains(expectedName, failure);
        }

        [Fact]
        public void BothRefreshModesConfiguredStopsTheHostAndNamesBoth()
        {
            var failure = StartFailure(new Dictionary<string, string?>
            {
                ["Epg:RefreshInterval"] = "00:05:00"
            });

            Assert.Contains("Epg:RefreshTime", failure);
            Assert.Contains("Epg:RefreshInterval", failure);
        }

        [Fact]
        public void AnEnabledSectionWithNoRefreshModeStopsTheHost()
        {
            var failure = StartFailure(new Dictionary<string, string?>
            {
                ["Epg:Enabled"] = "true",
                ["Epg:RefreshTime"] = string.Empty
            });

            Assert.Contains("Epg:Enabled", failure);
            Assert.Contains("Epg:RefreshTime", failure);
            Assert.Contains("Epg:RefreshInterval", failure);
        }

        [Fact]
        public void ANonPositiveIntervalStopsTheHostUnderItsSettingName()
        {
            var failure = StartFailure(new Dictionary<string, string?>
            {
                ["Epg:RefreshTime"] = string.Empty,
                ["Epg:RefreshInterval"] = "00:00:00"
            });

            Assert.Contains("Epg:RefreshInterval", failure);
        }

        [Fact]
        public void ANonBooleanEnabledFailsBindingAndNamesTheKey()
        {
            var failure = StartFailure(new Dictionary<string, string?>
            {
                ["Epg:Enabled"] = "not-a-boolean"
            });

            Assert.Contains("Epg:Enabled", failure);
        }

        /// <summary>
        /// Starts a factory over the fixture's containers with one or more overridden settings
        /// and returns the concatenated message chain of the startup exception.
        /// </summary>
        private string StartFailure(IReadOnlyDictionary<string, string?> settings)
        {
            using var factory = new FluxyApiFactory(
                Fixture.PostgresConnectionString,
                Fixture.RedisConnectionString,
                Fixture.Email,
                Fixture.Recaptcha,
                Fixture.GeoIp,
                Fixture.Clock,
                extraSettings: settings);

            var exception = Assert.ThrowsAny<Exception>(() =>
            {
                using var client = factory.CreateClient();
            });

            var messages = new List<string>();
            for (Exception? current = exception; current is not null; current = current.InnerException)
            {
                messages.Add(current.Message);
            }

            return string.Join(" | ", messages);
        }
    }
}
