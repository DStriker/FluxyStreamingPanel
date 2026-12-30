using Fluxy.Application.PublicAccess.Services;
using Fluxy.Core.PublicAccess.Interfaces;
using Fluxy.Core.PublicAccess.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Fluxy.UnitTests.PublicAccess
{
    /// <summary>
    /// The hosted firewall reconciler: one sweep opens a scope and calls the firewall service;
    /// the background loop is inert in the Testing environment.
    /// </summary>
    public sealed class PublicApiFirewallReconcilerTests
    {
        [Fact]
        public async Task RunOnceOpensAScopeAndReconciles()
        {
            var firewall = new FakeFirewall();
            using var provider = BuildProvider(firewall);
            var reconciler = new PublicApiFirewallReconciler(
                provider.GetRequiredService<IServiceScopeFactory>(),
                Options.Create(new PublicApiOptions()),
                new FakeEnvironment("Production"),
                new FakeTimeProvider(),
                NullLogger<PublicApiFirewallReconciler>.Instance);

            await reconciler.RunOnceAsync(TestContext.Current.CancellationToken);

            Assert.Equal(1, firewall.Calls);
        }

        [Fact]
        public async Task ExecuteIsInertInTheTestingEnvironment()
        {
            var firewall = new FakeFirewall();
            using var provider = BuildProvider(firewall);
            var reconciler = new PublicApiFirewallReconciler(
                provider.GetRequiredService<IServiceScopeFactory>(),
                Options.Create(new PublicApiOptions()),
                new FakeEnvironment("Testing"),
                new FakeTimeProvider(),
                NullLogger<PublicApiFirewallReconciler>.Instance);

            await reconciler.StartAsync(TestContext.Current.CancellationToken);
            await reconciler.StopAsync(TestContext.Current.CancellationToken);

            Assert.Equal(0, firewall.Calls);
        }

        private static ServiceProvider BuildProvider(FakeFirewall firewall)
            => new ServiceCollection()
                .AddScoped<IPublicApiFirewallService>(_ => firewall)
                .BuildServiceProvider();

        private sealed class FakeFirewall : IPublicApiFirewallService
        {
            public int Calls { get; private set; }

            public Task ReconcileAsync(CancellationToken cancellationToken = default)
            {
                Calls += 1;
                return Task.CompletedTask;
            }
        }

        private sealed class FakeEnvironment : IHostEnvironment
        {
            public FakeEnvironment(string name) => EnvironmentName = name;

            public string EnvironmentName { get; set; }

            public string ApplicationName { get; set; } = "Fluxy.UnitTests";

            public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

            public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        }
    }
}
