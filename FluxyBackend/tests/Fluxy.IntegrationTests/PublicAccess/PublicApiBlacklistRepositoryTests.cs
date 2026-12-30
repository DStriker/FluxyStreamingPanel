using Fluxy.Core.Blacklists.Commands;
using Fluxy.Core.Blacklists.Enums;
using Fluxy.Core.Blacklists.Repositories;
using Fluxy.Core.Persistence.Interfaces;
using Fluxy.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Fluxy.IntegrationTests.PublicAccess
{
    /// <summary>
    /// Blacklist repository integration for expiry/is-auto round trip, active matching reads,
    /// atomic blocked-attempts increments and expired automatic cleanup.
    /// </summary>
    public sealed class PublicApiBlacklistRepositoryTests : PublicApiIntegrationTestBase
    {
        public PublicApiBlacklistRepositoryTests(FluxyFixture fixture)
            : base(fixture)
        {
        }

        [Fact]
        public async Task AutoBanFieldsRoundTripAndBlockedAttemptsIncrementAtomically()
        {
            var ct = TestContext.Current.CancellationToken;
            var now = Fixture.Clock.GetUtcNow();
            var expiry = now.AddHours(24);

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var repository = services.GetRequiredService<IBlacklistEntryRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await repository.AddAsync(
                BlacklistType.Ip,
                new BlacklistEntryWrite
                {
                    Value = "203.0.113.90",
                    Note = null,
                    ExpiresAt = expiry,
                    IsAuto = true
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            var stored = await repository.GetAsync(id, ct);
            Assert.NotNull(stored);
            Assert.True(stored.IsAuto);
            Assert.InRange(
                stored.ExpiresAt!.Value,
                expiry.AddMilliseconds(-1),
                expiry.AddMilliseconds(1));

            await repository.IncrementBlockedAttemptsAsync(id, ct);
            await repository.IncrementBlockedAttemptsAsync(id, ct);

            var afterIncrement = await repository.GetAsync(id, ct);
            Assert.Equal(2, afterIncrement!.BlockedAttempts);

            var active = await repository.ListActiveAsync(now, ct);
            Assert.Contains(active, entry => entry.Id == id);

            var activeIp = await repository.ListActiveIpEntriesAsync(now, ct);
            Assert.Contains(activeIp, entry => entry.Id == id);
        }

        [Fact]
        public async Task ExpiredAutomaticEntriesAreIgnoredRemovedAndRefreshed()
        {
            var ct = TestContext.Current.CancellationToken;
            var now = Fixture.Clock.GetUtcNow();
            var expiredAt = now.AddMinutes(-1);

            await using var scope = Fixture.Factory.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            var repository = services.GetRequiredService<IBlacklistEntryRepository>();
            var unitOfWork = services.GetRequiredService<IUnitOfWork>();

            var id = await repository.AddAsync(
                BlacklistType.Ip,
                new BlacklistEntryWrite
                {
                    Value = "203.0.113.91",
                    Note = null,
                    ExpiresAt = expiredAt,
                    IsAuto = true
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            var active = await repository.ListActiveAsync(now, ct);
            Assert.DoesNotContain(active, entry => entry.Id == id);

            var expired = await repository.ListExpiredAutoAsync(now, ct);
            Assert.Contains(expired, entry => entry.Id == id);

            await repository.RefreshExpiryAsync(id, now.AddHours(24), ct);
            await unitOfWork.SaveChangesAsync(ct);
            Assert.Contains(
                await repository.ListActiveIpEntriesAsync(now, ct),
                entry => entry.Id == id);

            await ExecuteSqlAsync(
                "update blacklist_entries set expires_at = @expired where id = @id",
                ct,
                ("@expired", expiredAt),
                ("@id", id));

            var removed = await repository.RemoveExpiredAsync(now, ct);
            Assert.Contains(removed, entry => entry.Id == id);
            Assert.Null(await repository.GetAsync(id, ct));
        }
    }
}
