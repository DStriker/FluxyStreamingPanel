using System.Net;
using System.Net.Sockets;
using Fluxy.Core.Security.Models;

namespace Fluxy.Core.Security.Utils
{
    /// <summary>
    /// Builds the platform firewall invocations and parses their listings.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Linux</b> uses <c>iptables</c> (IPv4) and <c>ip6tables</c> (IPv6) with a dedicated
    /// <c>FLUXY_PUBLIC_BAN</c> chain jumped from <c>INPUT</c>. <b>Windows</b> uses Windows
    /// PowerShell with <c>New-NetFirewallRule</c>/<c>Remove-NetFirewallRule</c> and
    /// <c>Get-NetFirewallRule</c>/<c>Get-NetFirewallAddressFilter</c> scoped to the DisplayName
    /// prefix <c>Fluxy Public Ban (</c>. Both paths validate and canonicalize the address first;
    /// no shell string interpolation happens anywhere.
    /// </para>
    /// <para>
    /// The pure command construction lives in Core so the unit suite can assert argument
    /// construction, IP validation and command selection without referencing DataAccess or
    /// running a host tool.
    /// </para>
    /// </remarks>
    public static class FirewallRuleCommands
    {
        /// <summary>Dedicated Linux chain holding every Fluxy-managed block rule.</summary>
        public const string LinuxChainName = "FLUXY_PUBLIC_BAN";

        /// <summary>IPv4 iptables executable.</summary>
        public const string LinuxIptables = "iptables";

        /// <summary>IPv6 ip6tables executable.</summary>
        public const string LinuxIp6tables = "ip6tables";

        /// <summary>Windows PowerShell executable.</summary>
        public const string WindowsPowerShell = "powershell.exe";

        /// <summary>DisplayName prefix of every Fluxy-managed Windows firewall rule.</summary>
        public const string WindowsDisplayNamePrefix = "Fluxy Public Ban (";

        /// <summary>Child-process environment variable carrying the validated address on Windows.</summary>
        public const string WindowsAddressVariable = "FLUXY_BAN_IP";

        /// <summary>Constant PowerShell script adding (and replacing) one managed block rule.</summary>
        public const string WindowsAddScript = """
            $ErrorActionPreference = 'Stop'
            $ip = $env:FLUXY_BAN_IP
            $name = 'Fluxy Public Ban (' + $ip + ')'
            if (Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue) {
                Remove-NetFirewallRule -DisplayName $name
            }
            New-NetFirewallRule -DisplayName $name -Direction Inbound -Action Block -RemoteAddress $ip -Profile Any | Out-Null
            """;

        /// <summary>Constant PowerShell script removing one managed block rule when present.</summary>
        public const string WindowsRemoveScript = """
            $ErrorActionPreference = 'Stop'
            $ip = $env:FLUXY_BAN_IP
            Remove-NetFirewallRule -DisplayName ('Fluxy Public Ban (' + $ip + ')') -ErrorAction SilentlyContinue
            """;

        /// <summary>Constant PowerShell script listing the addresses of managed rules.</summary>
        public const string WindowsListScript = """
            $prefix = 'Fluxy Public Ban ('
            Get-NetFirewallRule -DisplayName ($prefix + '*') -ErrorAction SilentlyContinue |
                Get-NetFirewallAddressFilter |
                ForEach-Object { $_.RemoteAddress } |
                Sort-Object -Unique
            """;

        /// <summary>
        /// Validates and canonicalizes an IP literal. A hostname, CIDR or malformed value is
        /// refused before any host tool is invoked.
        /// </summary>
        /// <param name="value">Value as received.</param>
        /// <param name="canonical">Canonical address text when valid.</param>
        /// <param name="address">Parsed address when valid.</param>
        public static bool TryCanonicalizeAddress(
            string? value,
            out string canonical,
            out IPAddress? address)
        {
            canonical = string.Empty;
            address = null;

            var trimmed = value?.Trim();
            if (string.IsNullOrEmpty(trimmed) || !IPAddress.TryParse(trimmed, out var parsed))
            {
                return false;
            }

            address = parsed;
            canonical = parsed.ToString();

            return true;
        }

        /// <summary>The Linux tool matching the address family; IPv4 uses iptables, IPv6 ip6tables.</summary>
        /// <param name="address">Parsed client address.</param>
        public static string SelectLinuxBinary(IPAddress address)
            => address.AddressFamily is AddressFamily.InterNetworkV6
                ? LinuxIp6tables
                : LinuxIptables;

        /// <summary>The managed Windows DisplayName for one canonical address.</summary>
        /// <param name="canonicalAddress">Canonical IP literal.</param>
        public static string WindowsDisplayName(string canonicalAddress)
            => WindowsDisplayNamePrefix + canonicalAddress + ")";

        /// <summary>Creates the dedicated Linux chain for the address's family.</summary>
        /// <param name="address">Parsed address.</param>
        public static FirewallCommand LinuxCreateChain(IPAddress address)
            => Linux(address, "-N", LinuxChainName);

        /// <summary>Checks whether the INPUT jump into the managed Linux chain exists.</summary>
        /// <param name="address">Parsed address.</param>
        public static FirewallCommand LinuxCheckJump(IPAddress address)
            => Linux(address, "-C", "INPUT", "-j", LinuxChainName);

        /// <summary>Inserts the INPUT jump into the managed Linux chain at the top of INPUT.</summary>
        /// <param name="address">Parsed address.</param>
        public static FirewallCommand LinuxInsertJump(IPAddress address)
            => Linux(address, "-I", "INPUT", "1", "-j", LinuxChainName);

        /// <summary>Checks whether the managed chain already holds the address's DROP rule.</summary>
        /// <param name="address">Parsed address.</param>
        /// <param name="canonicalAddress">Canonical address text.</param>
        public static FirewallCommand LinuxCheckRule(IPAddress address, string canonicalAddress)
            => Linux(address, "-C", LinuxChainName, "-s", canonicalAddress, "-j", "DROP");

        /// <summary>Appends the address's DROP rule to the managed Linux chain.</summary>
        /// <param name="address">Parsed address.</param>
        /// <param name="canonicalAddress">Canonical address text.</param>
        public static FirewallCommand LinuxAddRule(IPAddress address, string canonicalAddress)
            => Linux(address, "-A", LinuxChainName, "-s", canonicalAddress, "-j", "DROP");

        /// <summary>Removes the address's DROP rule from the managed Linux chain.</summary>
        /// <param name="address">Parsed address.</param>
        /// <param name="canonicalAddress">Canonical address text.</param>
        public static FirewallCommand LinuxRemoveRule(IPAddress address, string canonicalAddress)
            => Linux(address, "-D", LinuxChainName, "-s", canonicalAddress, "-j", "DROP");

        /// <summary>Lists the managed Linux chain's rules.</summary>
        /// <param name="address">Parsed address; selects iptables or ip6tables.</param>
        public static FirewallCommand LinuxListRules(IPAddress address)
            => Linux(address, "-S", LinuxChainName);

        /// <summary>Builds the Windows PowerShell command adding or replacing one managed block rule.</summary>
        /// <param name="canonicalAddress">Canonical IP literal.</param>
        public static FirewallCommand WindowsAddRule(string canonicalAddress)
            => Windows(canonicalAddress, WindowsAddScript);

        /// <summary>Builds the Windows PowerShell command removing one managed block rule.</summary>
        /// <param name="canonicalAddress">Canonical IP literal.</param>
        public static FirewallCommand WindowsRemoveRule(string canonicalAddress)
            => Windows(canonicalAddress, WindowsRemoveScript);

        /// <summary>Builds the Windows PowerShell command listing managed addresses.</summary>
        public static FirewallCommand WindowsListRules()
            => new()
            {
                FileName = WindowsPowerShell,
                Arguments = PowerShellArguments(WindowsListScript)
            };

        /// <summary>
        /// Extracts managed addresses from the <c>iptables -S FLUXY_PUBLIC_BAN</c> output.
        /// Only <c>-s</c> rules with a full-host prefix or no prefix and a DROP target count.
        /// </summary>
        /// <param name="output">Combined standard output of one or both tools.</param>
        public static IReadOnlyList<string> ParseLinuxManagedAddresses(string output)
        {
            var addresses = new List<string>();

            foreach (var rawLine in SplitLines(output))
            {
                var line = rawLine.Trim();
                if (!line.Contains("-j DROP", StringComparison.Ordinal))
                {
                    continue;
                }

                var tokens = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var sourceIndex = Array.IndexOf(tokens, "-s");
                if (sourceIndex < 0 || sourceIndex + 1 >= tokens.Length)
                {
                    continue;
                }

                if (!TryStripFullHostMask(tokens[sourceIndex + 1], out var literal))
                {
                    continue;
                }

                if (TryCanonicalizeAddress(literal, out var canonical, out _))
                {
                    addresses.Add(canonical);
                }
            }

            return addresses.Distinct(StringComparer.Ordinal).ToList();
        }

        /// <summary>Extracts managed addresses from the Windows PowerShell listing output.</summary>
        /// <param name="output">Standard output of <see cref="WindowsListScript"/>.</param>
        public static IReadOnlyList<string> ParseWindowsManagedAddresses(string output)
        {
            var addresses = new List<string>();

            foreach (var rawLine in SplitLines(output))
            {
                if (TryCanonicalizeAddress(rawLine, out var canonical, out _))
                {
                    addresses.Add(canonical);
                }
            }

            return addresses.Distinct(StringComparer.Ordinal).ToList();
        }

        private static FirewallCommand Linux(IPAddress address, params string[] arguments)
            => new()
            {
                FileName = SelectLinuxBinary(address),
                Arguments = arguments
            };

        private static FirewallCommand Windows(string canonicalAddress, string script)
            => new()
            {
                FileName = WindowsPowerShell,
                Arguments = PowerShellArguments(script),
                EnvironmentVariable = WindowsAddressVariable,
                EnvironmentValue = canonicalAddress
            };

        private static IReadOnlyList<string> PowerShellArguments(string script)
            => ["-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script];

        private static bool TryStripFullHostMask(string token, out string literal)
        {
            literal = string.Empty;

            var slash = token.IndexOf('/');
            if (slash < 0)
            {
                literal = token;
                return true;
            }

            var prefix = token[(slash + 1)..];

            if (prefix is not ("32" or "128"))
            {
                return false;
            }

            literal = token[..slash];
            return true;
        }

        private static IEnumerable<string> SplitLines(string output)
            => output.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
    }
}
