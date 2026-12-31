using Fluxy.Core.Requests.Enums;
using Fluxy.Core.Requests.Utils;

namespace Fluxy.UnitTests.Requests
{
    /// <summary>
    /// The wire vocabulary of the API request failure log: each reason has exactly one snake_case
    /// name, and that name is the only spelling a filter accepts.
    /// </summary>
    /// <remarks>
    /// The wire name is what a query string and a response carry, while the enum member is what
    /// the database stores. A name added on one side and forgotten on the other would make a filter
    /// silently refuse a value the screen offers, which is why the round trip is pinned for all six
    /// members rather than for a representative two.
    /// </remarks>
    public sealed class ApiRequestFailureReasonsTests
    {
        [Theory]
        [InlineData(ApiRequestFailureReason.UnknownId, "unknown_id")]
        [InlineData(ApiRequestFailureReason.GeoIpViolation, "geo_ip_violation")]
        [InlineData(ApiRequestFailureReason.AuthFailed, "auth_failed")]
        [InlineData(ApiRequestFailureReason.TooManyConnections, "too_many_connections")]
        [InlineData(ApiRequestFailureReason.SubscriptionExpired, "subscription_expired")]
        [InlineData(ApiRequestFailureReason.UserBlocked, "user_blocked")]
        [InlineData(ApiRequestFailureReason.RateLimited, "rate_limited")]
        [InlineData(ApiRequestFailureReason.Blacklisted, "blacklisted")]
        [InlineData(ApiRequestFailureReason.UserAgentRequired, "user_agent_required")]
        [InlineData(ApiRequestFailureReason.IpRestricted, "ip_restricted")]
        [InlineData(ApiRequestFailureReason.UserAgentRestricted, "user_agent_restricted")]
        [InlineData(ApiRequestFailureReason.CountryRestricted, "country_restricted")]
        [InlineData(ApiRequestFailureReason.IspRestricted, "isp_restricted")]
        [InlineData(ApiRequestFailureReason.StreamUnavailable, "stream_unavailable")]
        public void EveryMemberHasOneWireNameAndParsesBackToItself(
            ApiRequestFailureReason reason,
            string wire)
        {
            Assert.Equal(wire, ApiRequestFailureReasons.WireName(reason));

            Assert.True(ApiRequestFailureReasons.TryParseWire(wire, out var parsed));
            Assert.Equal(reason, parsed);
        }

        [Theory]
        [InlineData("UNKNOWN_ID", ApiRequestFailureReason.UnknownId)]
        [InlineData(" Geo_Ip_Violation ", ApiRequestFailureReason.GeoIpViolation)]
        [InlineData("AUTH_FAILED", ApiRequestFailureReason.AuthFailed)]
        [InlineData("Too_Many_Connections", ApiRequestFailureReason.TooManyConnections)]
        [InlineData("SUBSCRIPTION_EXPIRED", ApiRequestFailureReason.SubscriptionExpired)]
        [InlineData(" user_blocked ", ApiRequestFailureReason.UserBlocked)]
        public void AWireNameIsReadCaseInsensitivelyAndTrimmed(
            string value,
            ApiRequestFailureReason expected)
        {
            Assert.True(ApiRequestFailureReasons.TryParseWire(value, out var parsed));
            Assert.Equal(expected, parsed);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("unknown")]
        [InlineData("unknown-id")]
        [InlineData("UnknownId")]
        [InlineData("auth failed")]
        [InlineData("blocked")]
        public void AnythingElseNamesNoReason(string? value)
        {
            Assert.False(ApiRequestFailureReasons.TryParseWire(value, out var parsed));
            Assert.Equal(default, parsed);
        }

        [Fact]
        public void TheCatalogHoldsExactlyTheFourteenMembersInSchemaOrder()
        {
            Assert.Equal(
                [
                    ApiRequestFailureReason.UnknownId,
                    ApiRequestFailureReason.GeoIpViolation,
                    ApiRequestFailureReason.AuthFailed,
                    ApiRequestFailureReason.TooManyConnections,
                    ApiRequestFailureReason.SubscriptionExpired,
                    ApiRequestFailureReason.UserBlocked,
                    ApiRequestFailureReason.RateLimited,
                    ApiRequestFailureReason.Blacklisted,
                    ApiRequestFailureReason.UserAgentRequired,
                    ApiRequestFailureReason.IpRestricted,
                    ApiRequestFailureReason.UserAgentRestricted,
                    ApiRequestFailureReason.CountryRestricted,
                    ApiRequestFailureReason.IspRestricted,
                    ApiRequestFailureReason.StreamUnavailable
                ],
                ApiRequestFailureReasons.All);

            Assert.Equal(
                ApiRequestFailureReasons.All,
                Enum.GetValues<ApiRequestFailureReason>());
        }

        [Fact]
        public void ExistingNumericValuesStayUntouchedAndNewMembersAppendAtTheEnd()
        {
            Assert.Equal(0, (int)ApiRequestFailureReason.UnknownId);
            Assert.Equal(1, (int)ApiRequestFailureReason.GeoIpViolation);
            Assert.Equal(2, (int)ApiRequestFailureReason.AuthFailed);
            Assert.Equal(3, (int)ApiRequestFailureReason.TooManyConnections);
            Assert.Equal(4, (int)ApiRequestFailureReason.SubscriptionExpired);
            Assert.Equal(5, (int)ApiRequestFailureReason.UserBlocked);
            Assert.Equal(6, (int)ApiRequestFailureReason.RateLimited);
            Assert.Equal(7, (int)ApiRequestFailureReason.Blacklisted);
            Assert.Equal(8, (int)ApiRequestFailureReason.UserAgentRequired);
            Assert.Equal(9, (int)ApiRequestFailureReason.IpRestricted);
            Assert.Equal(10, (int)ApiRequestFailureReason.UserAgentRestricted);
            Assert.Equal(11, (int)ApiRequestFailureReason.CountryRestricted);
            Assert.Equal(12, (int)ApiRequestFailureReason.IspRestricted);
            Assert.Equal(13, (int)ApiRequestFailureReason.StreamUnavailable);
        }

        [Fact]
        public void AValueThatNamesNoMemberHasNoWireName()
        {
            Assert.Throws<ArgumentOutOfRangeException>(
                () => ApiRequestFailureReasons.WireName((ApiRequestFailureReason)99));
        }

        [Fact]
        public void TheHintNamesEveryWireValue()
        {
            foreach (var reason in ApiRequestFailureReasons.All)
            {
                Assert.Contains(
                    ApiRequestFailureReasons.WireName(reason),
                    ApiRequestFailureReasons.UnknownReasonHint,
                    StringComparison.Ordinal);
            }
        }
    }
}
