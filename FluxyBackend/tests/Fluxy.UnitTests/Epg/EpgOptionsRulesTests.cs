using Fluxy.Application.Epg.Utils;
using Fluxy.Core.Epg.Options;

namespace Fluxy.UnitTests.Epg
{
    /// <summary>
    /// The <c>Epg</c> configuration rules: every invalid value refused under the setting name
    /// an operator has to go and fix, regardless of whether the scheduler is enabled.
    /// </summary>
    public sealed class EpgOptionsRulesTests
    {
        [Fact]
        public void TheShippedDefaultsAreValid()
        {
            var options = new EpgOptions();

            Assert.Empty(EpgOptionsRules.Validate(options));
        }

        [Fact]
        public void TheDefaultProgrammeLimitIsAlignedWithTheDecodedByteCap()
        {
            var options = new EpgOptions();

            Assert.Equal(1_000_000, options.MaxProgrammesPerSource);
            Assert.Empty(EpgOptionsRules.Validate(options));
        }

        [Fact]
        public void TheShippedGuideLimitsMatchLargeRealGuideDefaults()
        {
            var options = new EpgOptions();

            Assert.Equal(300, options.RequestTimeoutSeconds);
            Assert.Equal(26_214_400, options.MaxDownloadBytes);
            Assert.Equal(536_870_912, options.MaxDecompressedBytes);
            Assert.Equal(1_000_000, options.MaxProgrammesPerSource);
            Assert.Empty(EpgOptionsRules.Validate(options));
        }

        [Fact]
        public void EnabledDailyAndIntervalModesAreBothValid()
        {
            var daily = Valid();
            daily.Enabled = true;

            Assert.Empty(EpgOptionsRules.Validate(daily));

            var interval = new EpgOptions
            {
                Enabled = true,
                RefreshTime = null,
                RefreshInterval = TimeSpan.FromHours(1)
            };

            Assert.Empty(EpgOptionsRules.Validate(interval));
        }

        [Fact]
        public void AWhitespaceRefreshTimeCountsAsOmitted()
        {
            var options = new EpgOptions
            {
                Enabled = true,
                RefreshTime = "   ",
                RefreshInterval = TimeSpan.FromMinutes(30)
            };

            Assert.Empty(EpgOptionsRules.Validate(options));

            // The same whitespace value with no interval is a valid disabled section, but an
            // enabled one is refused for naming no mode at all.
            options.Enabled = false;
            options.RefreshInterval = null;
            Assert.Empty(EpgOptionsRules.Validate(options));
        }

        [Fact]
        public void BothModesConfiguredFailsEvenWhenDisabled()
        {
            var options = Valid();
            options.Enabled = false;
            options.RefreshTime = "03:00";
            options.RefreshInterval = TimeSpan.FromMinutes(15);

            var errors = EpgOptionsRules.Validate(options);

            var message = Assert.Single(errors);
            Assert.Contains("Epg:RefreshTime", message);
            Assert.Contains("Epg:RefreshInterval", message);
        }

        [Fact]
        public void AnEnabledSectionWithNoModeIsRefusedAndANamedSettingIsReported()
        {
            var options = new EpgOptions
            {
                Enabled = true,
                RefreshTime = null,
                RefreshInterval = null
            };

            var message = Assert.Single(EpgOptionsRules.Validate(options));

            Assert.Contains("Epg:Enabled", message);
            Assert.Contains("Epg:RefreshTime", message);
            Assert.Contains("Epg:RefreshInterval", message);
        }

        [Fact]
        public void ADisabledSectionWithNoModeIsValid()
        {
            var options = new EpgOptions
            {
                Enabled = false,
                RefreshTime = null,
                RefreshInterval = null
            };

            Assert.Empty(EpgOptionsRules.Validate(options));
        }

        [Theory]
        [InlineData("24:00")]
        [InlineData("3:00")]
        [InlineData("03:60")]
        [InlineData("03:0")]
        [InlineData("junk")]
        [InlineData("-1:00")]
        public void AMalformedRefreshTimeIsRefusedUnderItsSettingName(string value)
        {
            var options = Valid();
            options.RefreshTime = value;

            var message = Assert.Single(EpgOptionsRules.Validate(options));

            Assert.Contains("Epg:RefreshTime", message);
        }

        [Theory]
        [InlineData("00:00")]
        [InlineData("03:00")]
        [InlineData("23:59")]
        public void AWellFormedRefreshTimeIsAccepted(string value)
        {
            var options = Valid();
            options.RefreshTime = value;

            Assert.Empty(EpgOptionsRules.Validate(options));
        }

        [Fact]
        public void ANonPositiveRefreshIntervalIsRefusedUnderItsSettingName()
        {
            var options = Valid();
            options.RefreshTime = null;
            options.RefreshInterval = TimeSpan.Zero;

            Assert.Contains("Epg:RefreshInterval", Assert.Single(EpgOptionsRules.Validate(options)));

            options.RefreshInterval = TimeSpan.FromSeconds(-1);
            Assert.Contains("Epg:RefreshInterval", Assert.Single(EpgOptionsRules.Validate(options)));
        }

        [Fact]
        public void EachLimitIsRefusedUnderItsOwnSettingName()
        {
            var cases = new (Action<EpgOptions> Break, string Setting)[]
            {
                (options => options.TickSeconds = 0, "Epg:TickSeconds"),
                (options => options.TickSeconds = -5, "Epg:TickSeconds"),
                (options => options.RequestTimeoutSeconds = 0, "Epg:RequestTimeoutSeconds"),
                (options => options.MaxDownloadBytes = 0, "Epg:MaxDownloadBytes"),
                (options => options.MaxDownloadBytes = -1, "Epg:MaxDownloadBytes"),
                (options => options.MaxDecompressedBytes = 0, "Epg:MaxDecompressedBytes"),
                (options => options.MaxProgrammesPerSource = 0, "Epg:MaxProgrammesPerSource"),
                (options => options.GuideCacheTtlSeconds = 0, "Epg:GuideCacheTtlSeconds"),
                (options => options.GuideCacheTtlSeconds = -30, "Epg:GuideCacheTtlSeconds")
            };

            foreach (var (breakOption, setting) in cases)
            {
                var options = Valid();
                breakOption(options);

                var message = Assert.Single(EpgOptionsRules.Validate(options));

                Assert.Contains(setting, message);
            }
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("Not/AZone")]
        public void AnUnusableTimeZoneIsRefusedUnderItsSettingName(string value)
        {
            var options = Valid();
            options.TimeZone = value;

            Assert.Contains("Epg:TimeZone", Assert.Single(EpgOptionsRules.Validate(options)));
        }

        [Theory]
        [InlineData("UTC")]
        [InlineData("Europe/Berlin")]
        public void AResolvableTimeZoneIsAccepted(string value)
        {
            var options = Valid();
            options.TimeZone = value;

            Assert.Empty(EpgOptionsRules.Validate(options));
        }

        [Fact]
        public void TheInterfaceValidatorReportsTheSameMessages()
        {
            var broken = Valid();
            broken.TickSeconds = 0;

            Microsoft.Extensions.Options.IValidateOptions<EpgOptions> validator = new EpgOptionsRules();

            var result = validator.Validate(null, broken);

            Assert.True(result.Failed);
            Assert.Contains("Epg:TickSeconds", Assert.Single(result.Failures));
        }

        private static EpgOptions Valid()
        {
            var options = new EpgOptions
            {
                Enabled = false,
                RefreshTime = "03:00",
                TimeZone = "UTC"
            };

            Assert.Empty(EpgOptionsRules.Validate(options));

            return options;
        }
    }
}
