using System.Net;
using Fluxy.Core.Security.Utils;

namespace Fluxy.UnitTests.Security
{
    /// <summary>
    /// Pure firewall command construction: IP validation/canonicalization, Linux/Windows command
    /// selection, parameterized arguments, environment-variable address passing and listing
    /// parsers.
    /// </summary>
    public sealed class FirewallRuleCommandsTests
    {
        [Theory]
        [InlineData("203.0.113.5", "203.0.113.5")]
        [InlineData(" 2001:0db8:0:0::1 ", "2001:db8::1")]
        public void ValidAddressesAreCanonicalized(string input, string expected)
        {
            Assert.True(FirewallRuleCommands.TryCanonicalizeAddress(input, out var canonical, out var address));
            Assert.Equal(expected, canonical);
            Assert.NotNull(address);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData("example.com")]
        [InlineData("203.0.113.0/24")]
        [InlineData("300.1.2.3")]
        public void InvalidAddressesAreRefusedBeforeAnyHostToolRuns(string? input)
        {
            Assert.False(FirewallRuleCommands.TryCanonicalizeAddress(input, out _, out var address));
            Assert.Null(address);
        }

        [Fact]
        public void LinuxSelectsIptablesForIpv4AndIp6tablesForIpv6()
        {
            Assert.Equal(FirewallRuleCommands.LinuxIptables, FirewallRuleCommands.SelectLinuxBinary(IPAddress.Parse("203.0.113.5")));
            Assert.Equal(FirewallRuleCommands.LinuxIp6tables, FirewallRuleCommands.SelectLinuxBinary(IPAddress.Parse("2001:db8::1")));

            var v4 = FirewallRuleCommands.LinuxAddRule(IPAddress.Parse("203.0.113.5"), "203.0.113.5");
            Assert.Equal("iptables", v4.FileName);
            Assert.Equal(["-A", "FLUXY_PUBLIC_BAN", "-s", "203.0.113.5", "-j", "DROP"], v4.Arguments);

            var v6 = FirewallRuleCommands.LinuxAddRule(IPAddress.Parse("2001:db8::1"), "2001:db8::1");
            Assert.Equal("ip6tables", v6.FileName);
            Assert.Equal(["-A", "FLUXY_PUBLIC_BAN", "-s", "2001:db8::1", "-j", "DROP"], v6.Arguments);
        }

        [Fact]
        public void LinuxChainJumpRemoveAndListCommandsAreParameterized()
        {
            var address = IPAddress.Parse("203.0.113.5");

            Assert.Equal(["-N", "FLUXY_PUBLIC_BAN"], FirewallRuleCommands.LinuxCreateChain(address).Arguments);
            Assert.Equal(["-C", "INPUT", "-j", "FLUXY_PUBLIC_BAN"], FirewallRuleCommands.LinuxCheckJump(address).Arguments);
            Assert.Equal(["-I", "INPUT", "1", "-j", "FLUXY_PUBLIC_BAN"], FirewallRuleCommands.LinuxInsertJump(address).Arguments);
            Assert.Equal(["-C", "FLUXY_PUBLIC_BAN", "-s", "203.0.113.5", "-j", "DROP"], FirewallRuleCommands.LinuxCheckRule(address, "203.0.113.5").Arguments);
            Assert.Equal(["-D", "FLUXY_PUBLIC_BAN", "-s", "203.0.113.5", "-j", "DROP"], FirewallRuleCommands.LinuxRemoveRule(address, "203.0.113.5").Arguments);
            Assert.Equal(["-S", "FLUXY_PUBLIC_BAN"], FirewallRuleCommands.LinuxListRules(address).Arguments);

            var address6 = IPAddress.Parse("2001:db8::1");
            Assert.Equal("ip6tables", FirewallRuleCommands.LinuxCreateChain(address6).FileName);
            Assert.Equal("ip6tables", FirewallRuleCommands.LinuxCheckJump(address6).FileName);
            Assert.Equal(["-C", "INPUT", "-j", "FLUXY_PUBLIC_BAN"], FirewallRuleCommands.LinuxCheckJump(address6).Arguments);
            Assert.Equal(["-I", "INPUT", "1", "-j", "FLUXY_PUBLIC_BAN"], FirewallRuleCommands.LinuxInsertJump(address6).Arguments);
        }

        [Fact]
        public void WindowsAddAndRemoveUseConstantScriptsAndPassTheAddressThroughEnvironment()
        {
            const string address = "203.0.113.5";

            var add = FirewallRuleCommands.WindowsAddRule(address);
            Assert.Equal("powershell.exe", add.FileName);
            Assert.Equal("FLUXY_BAN_IP", add.EnvironmentVariable);
            Assert.Equal(address, add.EnvironmentValue);
            Assert.DoesNotContain(add.Arguments, argument => argument.Contains(address, StringComparison.Ordinal));
            Assert.Contains(add.Arguments, argument => argument.Contains("New-NetFirewallRule", StringComparison.Ordinal));

            var remove = FirewallRuleCommands.WindowsRemoveRule(address);
            Assert.Equal(address, remove.EnvironmentValue);
            Assert.DoesNotContain(remove.Arguments, argument => argument.Contains(address, StringComparison.Ordinal));
            Assert.Contains(remove.Arguments, argument => argument.Contains("Remove-NetFirewallRule", StringComparison.Ordinal));
        }

        [Fact]
        public void WindowsListUsesManagedDisplayNamePrefixAndAddressFilter()
        {
            var list = FirewallRuleCommands.WindowsListRules();

            Assert.Equal("powershell.exe", list.FileName);
            Assert.Contains(list.Arguments, argument => argument.Contains("Get-NetFirewallRule", StringComparison.Ordinal));
            Assert.Contains(list.Arguments, argument => argument.Contains("Get-NetFirewallAddressFilter", StringComparison.Ordinal));
            Assert.Contains(list.Arguments, argument => argument.Contains("Fluxy Public Ban (", StringComparison.Ordinal));
            Assert.Equal("Fluxy Public Ban (203.0.113.5)", FirewallRuleCommands.WindowsDisplayName("203.0.113.5"));
        }

        [Fact]
        public void LinuxListingParsesOnlyManagedFullHostDropRules()
        {
            const string output = """
                -N FLUXY_PUBLIC_BAN
                -A FLUXY_PUBLIC_BAN -s 203.0.113.5/32 -j DROP
                -A FLUXY_PUBLIC_BAN -s 2001:db8::1/128 -j DROP
                -A FLUXY_PUBLIC_BAN -s 198.51.100.0/24 -j DROP
                -A FLUXY_PUBLIC_BAN -s 198.51.100.7/32 -j ACCEPT
                """;

            Assert.Equal(
                ["203.0.113.5", "2001:db8::1"],
                FirewallRuleCommands.ParseLinuxManagedAddresses(output));
        }

        [Fact]
        public void WindowsListingParsesManagedAddressesAndIgnoresOtherValues()
        {
            const string output = "203.0.113.5\r\nAny\r\n2001:0db8::1\r\n203.0.113.5\r\n";

            Assert.Equal(
                ["203.0.113.5", "2001:db8::1"],
                FirewallRuleCommands.ParseWindowsManagedAddresses(output));
        }
    }
}
