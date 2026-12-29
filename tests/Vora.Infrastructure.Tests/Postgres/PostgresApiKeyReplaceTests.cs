using Microsoft.EntityFrameworkCore;
using Vora.Application.Integrations;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresApiKeyReplaceTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private async Task<ApiKey> SeedAsync(DateTime? expiresAt)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var account = new User { Email = $"{tag}@example.com", DisplayName = "Andy" };
        var profile = new UserProfile { Name = "Home Assistant", UserId = account.Id };
        var secret = ApiKeyFormat.NewKey();
        var key = new ApiKey
        {
            Name = "Home Assistant " + tag,
            Prefix = ApiKeyFormat.PrefixOf(secret),
            KeyHash = ApiKeyFormat.Hash(secret),
            Scopes = [ApiScopes.LibraryRead],
            ProfileId = profile.Id,
            ExpiresAt = expiresAt,
            LastUsedAt = DateTime.UtcNow.AddDays(-40),
            LastUsedFrom = "192.168.1.20"
        };
        await using var seed = database.NewContext();
        seed.AddRange(account, profile, key);
        await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        return key;
    }

    private async Task<ApiKey> ReadAsync(Guid id)
    {
        await using var db = database.NewContext();
        return await db.ApiKeys.AsNoTracking().SingleAsync(k => k.Id == id, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task Replacing_an_expired_key_writes_the_new_secret_and_its_expiry_in_one_go()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var key = await SeedAsync(DateTime.UtcNow.AddDays(-1));
        var secret = ApiKeyFormat.NewKey();
        var newExpiry = DateTime.UtcNow.AddDays(30);

        await using (var db = database.NewContext())
        {
            (await new ApiKeyRepository(db).ReplaceSecretAsync(key.Id, ApiKeyFormat.PrefixOf(secret), ApiKeyFormat.Hash(secret), newExpiry)).Should().BeTrue();
        }

        var replaced = await ReadAsync(key.Id);
        replaced.KeyHash.Should().Be(ApiKeyFormat.Hash(secret));
        replaced.Prefix.Should().Be(ApiKeyFormat.PrefixOf(secret));
        replaced.ExpiresAt.Should().BeCloseTo(newExpiry, TimeSpan.FromMilliseconds(1));
        replaced.LastUsedAt.Should().BeNull();
        replaced.LastUsedFrom.Should().BeNull();
    }

    [Fact]
    public async Task Replacing_a_key_without_an_expiry_keeps_the_one_it_has()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var expires = DateTime.UtcNow.AddDays(3);
        var dated = await SeedAsync(expires);
        var forever = await SeedAsync(null);

        await using (var db = database.NewContext())
        {
            var repository = new ApiKeyRepository(db);
            var secret = ApiKeyFormat.NewKey();
            (await repository.ReplaceSecretAsync(dated.Id, ApiKeyFormat.PrefixOf(secret), ApiKeyFormat.Hash(secret), null)).Should().BeTrue();
            secret = ApiKeyFormat.NewKey();
            (await repository.ReplaceSecretAsync(forever.Id, ApiKeyFormat.PrefixOf(secret), ApiKeyFormat.Hash(secret), null)).Should().BeTrue();
            (await repository.ReplaceSecretAsync(Guid.NewGuid(), ApiKeyFormat.PrefixOf(secret), ApiKeyFormat.Hash(secret), null)).Should().BeFalse();
        }

        (await ReadAsync(dated.Id)).ExpiresAt.Should().BeCloseTo(expires, TimeSpan.FromMilliseconds(1));
        (await ReadAsync(forever.Id)).ExpiresAt.Should().BeNull();
    }
}
