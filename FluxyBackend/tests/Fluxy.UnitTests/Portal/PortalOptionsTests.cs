using Fluxy.Core.Portal.Options;

namespace Fluxy.UnitTests.Portal
{
    /// <summary>Portal options clamp the sliding TTL into a TimeSpan-safe range.</summary>
    public sealed class PortalOptionsTests
    {
        [Fact]
        public void TokenTtlIsClampedAndNeverOverflows()
        {
            Assert.Equal(
                TimeSpan.FromMinutes(1440),
                new PortalOptions().TokenTtl);

            Assert.Equal(
                TimeSpan.FromMinutes(PortalOptions.MaxTokenTtlMinutes),
                new PortalOptions { TokenTtlMinutes = int.MaxValue }.TokenTtl);

            Assert.Equal(
                TimeSpan.FromMinutes(PortalOptions.MinTokenTtlMinutes),
                new PortalOptions { TokenTtlMinutes = -5 }.TokenTtl);

            Assert.Equal(
                TimeSpan.FromMinutes(PortalOptions.MinTokenTtlMinutes),
                new PortalOptions { TokenTtlMinutes = 0 }.TokenTtl);
        }
    }
}
