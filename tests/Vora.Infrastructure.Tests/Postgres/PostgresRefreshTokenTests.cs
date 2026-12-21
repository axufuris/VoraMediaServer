using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRefreshTokenTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private async Task<(User Account, AuthRefreshToken First, AuthRefreshToken Second)> SeedAsync(CancellationToken cancellationToken)
    {
        var tag = Guid.NewGuid().ToString("N")[..8];
        var account = new User { Email = $"{tag}@example.com", DisplayName = "Sam" };
        var familyId = Guid.NewGuid();
        var first = new AuthRefreshToken { FamilyId = familyId, UserId = account.Id, TokenHash = "first-" + tag, SecurityStamp = account.SecurityStamp, DeviceId = "tv-" + tag, ExpiresAt = DateTime.UtcNow.AddDays(30) };
        var second = new AuthRefreshToken { FamilyId = familyId, UserId = account.Id, TokenHash = "second-" + tag, SecurityStamp = account.SecurityStamp, DeviceId = "tv-" + tag, ExpiresAt = DateTime.UtcNow.AddDays(30) };
        await using var db = database.NewContext();
        db.Users.Add(account);
        db.AuthRefreshTokens.AddRange(first, second);
        await db.SaveChangesAsync(cancellationToken);
        return (account, first, second);
    }

    [Fact]
    public async Task A_token_is_retired_once_and_a_second_retire_of_it_fails()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, first, second) = await SeedAsync(cancellationToken);
        await using var db = database.NewContext();
        var repository = new UserRepository(db);

        (await repository.RetireAuthRefreshTokenAsync(first.Id, second.Id)).Should().BeTrue();
        (await repository.RetireAuthRefreshTokenAsync(first.Id, Guid.NewGuid())).Should().BeFalse();

        var retired = await repository.GetAuthRefreshTokenByIdAsync(first.Id);
        retired!.RevokedAt.Should().NotBeNull();
        retired.ReplacedById.Should().Be(second.Id);
        (await repository.GetAuthRefreshTokenByIdAsync(second.Id))!.RevokedAt.Should().BeNull();
    }

    [Fact]
    public async Task A_read_after_a_retire_sees_the_retire_even_when_the_token_was_read_before_it()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, first, second) = await SeedAsync(cancellationToken);
        await using var db = database.NewContext();
        var repository = new UserRepository(db);

        (await repository.GetAuthRefreshTokenByHashAsync(first.TokenHash))!.RevokedAt.Should().BeNull();
        await repository.RetireAuthRefreshTokenAsync(first.Id, second.Id);

        (await repository.GetAuthRefreshTokenByHashAsync(first.TokenHash))!.RevokedAt.Should().NotBeNull();
        (await repository.GetAuthRefreshTokenByIdAsync(first.Id))!.ReplacedById.Should().Be(second.Id);
    }

    [Fact]
    public async Task Pointing_a_retired_token_at_a_new_replacement_keeps_it_retired()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, first, second) = await SeedAsync(cancellationToken);
        await using var db = database.NewContext();
        var repository = new UserRepository(db);
        await repository.RetireAuthRefreshTokenAsync(first.Id, Guid.NewGuid());

        await repository.SetAuthRefreshTokenReplacementAsync(first.Id, second.Id);

        var retired = await repository.GetAuthRefreshTokenByIdAsync(first.Id);
        retired!.ReplacedById.Should().Be(second.Id);
        retired.RevokedAt.Should().NotBeNull();
    }
}
