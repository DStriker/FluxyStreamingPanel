using Fluxy.Core.Security.Interfaces;
using Fluxy.Core.Security.Models;
using Fluxy.Core.Security.Utils;

namespace Fluxy.IntegrationTests.Infrastructure.Fakes
{
    /// <summary>
    /// In-memory recording host-firewall fake. The production composition root registers a real
    /// OS adapter; the Testing host replaces it with this so no test ever runs iptables or
    /// PowerShell firewall cmdlets.
    /// </summary>
    public sealed class FakeFirewallBlocker : IFirewallBlocker
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, byte> _managed = new(StringComparer.Ordinal);
        private readonly List<string> _added = [];
        private readonly List<string> _removed = [];

        public bool FailAdds { get; set; }

        public bool FailRemoves { get; set; }

        public bool FailList { get; set; }

        public IReadOnlyList<string> Managed
        {
            get
            {
                lock (_gate)
                {
                    return _managed.Keys.OrderBy(value => value, StringComparer.Ordinal).ToList();
                }
            }
        }

        public IReadOnlyList<string> Added
        {
            get
            {
                lock (_gate)
                {
                    return _added.ToList();
                }
            }
        }

        public IReadOnlyList<string> Removed
        {
            get
            {
                lock (_gate)
                {
                    return _removed.ToList();
                }
            }
        }

        public void SeedManaged(params string[] addresses)
        {
            lock (_gate)
            {
                foreach (var address in addresses)
                {
                    _managed[Canonical(address)] = 0;
                }
            }
        }

        public void Reset()
        {
            lock (_gate)
            {
                _managed.Clear();
                _added.Clear();
                _removed.Clear();
                EnsureCalls = 0;
                FailAdds = false;
                FailRemoves = false;
                FailList = false;
            }
        }

        public int EnsureCalls { get; private set; }

        public Task EnsureManagedScopeAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            lock (_gate)
            {
                EnsureCalls += 1;
            }

            return Task.CompletedTask;
        }

        public Task AddAsync(string address, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var canonical = Canonical(address);

            lock (_gate)
            {
                _added.Add(canonical);

                if (FailAdds)
                {
                    throw new InvalidOperationException("The fake firewall was told to fail adds.");
                }

                _managed[canonical] = 0;
            }

            return Task.CompletedTask;
        }

        public Task RemoveAsync(string address, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var canonical = Canonical(address);

            lock (_gate)
            {
                _removed.Add(canonical);

                if (FailRemoves)
                {
                    throw new InvalidOperationException("The fake firewall was told to fail removes.");
                }

                _managed.Remove(canonical);
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<string>> ListManagedAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            lock (_gate)
            {
                if (FailList)
                {
                    return Task.FromException<IReadOnlyList<string>>(
                        new InvalidOperationException("The fake firewall was told to fail listing."));
                }

                return Task.FromResult<IReadOnlyList<string>>(
                    _managed.Keys.OrderBy(value => value, StringComparer.Ordinal).ToList());
            }
        }

        private static string Canonical(string address)
        {
            if (!FirewallRuleCommands.TryCanonicalizeAddress(address, out var canonical, out _))
            {
                throw new ArgumentException("A firewall rule needs a valid IPv4 or IPv6 literal.", nameof(address));
            }

            return canonical;
        }
    }
}
