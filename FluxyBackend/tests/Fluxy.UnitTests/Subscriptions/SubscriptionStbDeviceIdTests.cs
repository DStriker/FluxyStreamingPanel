using Fluxy.Application.Subscriptions.Utils;

namespace Fluxy.UnitTests.Subscriptions
{
    /// <summary>Three-state STB device id normalization on subscription writes.</summary>
    public sealed class SubscriptionStbDeviceIdTests
    {
        [Fact]
        public void StbDeviceIdIsTrimmedAndBlankClears()
        {
            var errors = new Dictionary<string, string[]>();

            Assert.Equal("ABC123", SubscriptionRules.ReadStbDeviceId("  ABC123  ", errors));
            Assert.Null(SubscriptionRules.ReadStbDeviceId("", errors));
            Assert.Null(SubscriptionRules.ReadStbDeviceId("   ", errors));
            Assert.Null(SubscriptionRules.ReadStbDeviceId(null, errors));
            Assert.Empty(errors);
        }

        [Fact]
        public void StbDeviceIdOver128IsRefused()
        {
            var errors = new Dictionary<string, string[]>();

            Assert.Equal(new string('x', 128), SubscriptionRules.ReadStbDeviceId(new string('x', 128), errors));
            Assert.Empty(errors);

            Assert.Null(SubscriptionRules.ReadStbDeviceId(new string('x', 129), errors));
            Assert.True(errors.ContainsKey("StbDeviceId"));
        }
    }
}
