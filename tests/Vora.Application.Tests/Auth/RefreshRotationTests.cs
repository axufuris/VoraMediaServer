using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Auth;
using Vora.Application.Email;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Auth;

public class RefreshRotationTests
{
    private const string Device = "living-room-tv";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly List<AuthRefreshToken> _tokens = [];
    private readonly User _account = new() { Email = "sam@example.com", DisplayName = "Sam" };
    private readonly AuthManager _manager;

    public RefreshRotationTests()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting());
        _users.GetUserByIdAsync(_account.Id).Returns(_account);
        _users.AddAuthRefreshTokenAsync(Arg.Any<AuthRefreshToken>()).Returns(call =>
        {
            _tokens.Add(Copy(call.Arg<AuthRefreshToken>()));
            return Task.CompletedTask;
        });
        _users.GetAuthRefreshTokenByHashAsync(Arg.Any<string>()).Returns(call =>
            Task.FromResult(Find(t => t.TokenHash == call.Arg<string>())));
        _users.GetAuthRefreshTokenByIdAsync(Arg.Any<Guid>()).Returns(call =>
            Task.FromResult(Find(t => t.Id == call.Arg<Guid>())));
        _users.RetireAuthRefreshTokenAsync(Arg.Any<Guid>(), Arg.Any<Guid?>()).Returns(call =>
        {
            var token = _tokens.SingleOrDefault(t => t.Id == call.ArgAt<Guid>(0) && t.RevokedAt == null);
            if (token == null)
            {
                return Task.FromResult(false);
            }

            token.RevokedAt = DateTime.UtcNow;
            token.ReplacedById = call.ArgAt<Guid?>(1);
            return Task.FromResult(true);
        });
        _users.SetAuthRefreshTokenReplacementAsync(Arg.Any<Guid>(), Arg.Any<Guid>()).Returns(call =>
        {
            _tokens.Single(t => t.Id == call.ArgAt<Guid>(0)).ReplacedById = call.ArgAt<Guid>(1);
            return Task.CompletedTask;
        });
        _users.RevokeAuthRefreshTokenFamilyAsync(Arg.Any<Guid>()).Returns(call =>
        {
            foreach (var token in _tokens.Where(t => t.FamilyId == call.Arg<Guid>() && t.RevokedAt == null))
            {
                token.RevokedAt = DateTime.UtcNow;
            }

            return Task.CompletedTask;
        });
        _users.RevokeAuthRefreshTokensForDeviceAsync(Arg.Any<Guid>(), Arg.Any<string>()).Returns(call =>
        {
            foreach (var token in _tokens.Where(t => t.UserId == call.ArgAt<Guid>(0) && t.DeviceId == call.ArgAt<string>(1) && t.RevokedAt == null))
            {
                token.RevokedAt = DateTime.UtcNow;
            }

            return Task.CompletedTask;
        });

        _manager = new AuthManager(
            _users,
            _settings,
            Options.Create(new JwtOptions { Issuer = "test", Audience = "test", SecretKey = new string('x', 64) }),
            Substitute.For<IEmailService>(),
            Substitute.For<IInvitationManager>(),
            Substitute.For<IClientDefaultsManager>(),
            Substitute.For<IAccessTemplateManager>(),
            new MemoryCache(new MemoryCacheOptions()),
            NullLogger<AuthManager>.Instance);
    }

    private AuthRefreshToken? Find(Func<AuthRefreshToken, bool> match) =>
        _tokens.SingleOrDefault(match) is { } token ? Copy(token) : null;

    private static AuthRefreshToken Copy(AuthRefreshToken token) => new()
    {
        Id = token.Id,
        FamilyId = token.FamilyId,
        UserId = token.UserId,
        TokenHash = token.TokenHash,
        SecurityStamp = token.SecurityStamp,
        DeviceId = token.DeviceId,
        SignInMethod = token.SignInMethod,
        CreatedAt = token.CreatedAt,
        ExpiresAt = token.ExpiresAt,
        RevokedAt = token.RevokedAt,
        ReplacedById = token.ReplacedById
    };

    private async Task<string> RefreshedAsync(string token, string? device = Device)
    {
        var result = await _manager.RefreshAsync(token, null, device);
        result.Should().NotBeNull();
        return result!.RefreshToken!;
    }

    private bool SignInIsAlive => _tokens.Any(t => t.RevokedAt == null);

    [Fact]
    public async Task A_refresh_rotates_the_token_and_the_new_one_refreshes_next()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);

        var second = await RefreshedAsync(first);
        var third = await RefreshedAsync(second);

        third.Should().NotBe(second).And.NotBe(first);
        _tokens.Should().HaveCount(3);
        _tokens.Count(t => t.RevokedAt == null).Should().Be(1);
    }

    [Fact]
    public async Task A_device_that_never_got_the_reply_to_its_refresh_is_answered_again_with_its_old_token()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);

        var again = await RefreshedAsync(first);

        (await RefreshedAsync(again)).Should().NotBeNullOrEmpty();
        SignInIsAlive.Should().BeTrue();
    }

    [Fact]
    public async Task The_old_token_keeps_being_answered_while_none_of_its_replies_arrive()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);
        await RefreshedAsync(first);

        var third = await RefreshedAsync(first);

        (await RefreshedAsync(third)).Should().NotBeNullOrEmpty();
        _tokens.Count(t => t.RevokedAt == null).Should().Be(1);
    }

    [Fact]
    public async Task A_lost_reply_answered_again_leaves_the_unreceived_token_dead_so_a_copy_of_it_ends_the_sign_in()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        var stolen = await RefreshedAsync(first);
        await RefreshedAsync(first);

        (await _manager.RefreshAsync(stolen, null, Device)).Should().BeNull();

        SignInIsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task An_older_token_than_the_last_one_replaced_ends_the_sign_in()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        var second = await RefreshedAsync(first);
        await RefreshedAsync(second);

        (await _manager.RefreshAsync(first, null, Device)).Should().BeNull();

        SignInIsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task A_replaced_token_from_another_device_ends_the_sign_in()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);

        (await _manager.RefreshAsync(first, null, "someone-elses-laptop")).Should().BeNull();

        SignInIsAlive.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task A_replaced_token_without_a_device_id_ends_the_sign_in(string? device)
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);

        (await _manager.RefreshAsync(first, null, device)).Should().BeNull();

        SignInIsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task A_token_signed_out_is_never_answered_again()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        var second = await RefreshedAsync(first);

        await _manager.RevokeRefreshTokenAsync(second);

        (await _manager.RefreshAsync(second, null, Device)).Should().BeNull();
        (await _manager.RefreshAsync(first, null, Device)).Should().BeNull();
        SignInIsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task A_new_sign_in_on_the_device_ends_the_old_one_and_its_replaced_token_is_refused()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);
        var fresh = await _manager.IssueRefreshTokenAsync(_account.Id, Device);

        (await _manager.RefreshAsync(first, null, Device)).Should().BeNull();

        (await RefreshedAsync(fresh)).Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task A_lost_reply_from_longer_ago_than_the_window_is_refused()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);
        var rotated = _tokens.Single(t => t.RevokedAt != null);
        rotated.RevokedAt = DateTime.UtcNow - UnansweredRotation.Window - TimeSpan.FromMinutes(1);

        (await _manager.RefreshAsync(first, null, Device)).Should().BeNull();

        SignInIsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task A_lost_reply_is_not_answered_after_the_password_changed()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);
        _account.SecurityStamp = Guid.NewGuid().ToString("N");

        (await _manager.RefreshAsync(first, null, Device)).Should().BeNull();

        SignInIsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task A_lost_reply_is_not_answered_once_the_account_is_turned_off()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        await RefreshedAsync(first);
        _account.DisabledAt = DateTime.UtcNow;

        (await _manager.RefreshAsync(first, null, Device)).Should().BeNull();

        SignInIsAlive.Should().BeFalse();
    }

    [Fact]
    public async Task A_refresh_that_loses_a_race_for_its_token_is_answered_as_a_lost_reply_and_leaves_no_spare_token()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        var presented = _tokens.Single();
        _users.GetAuthRefreshTokenByHashAsync(Arg.Any<string>()).Returns(Task.FromResult<AuthRefreshToken?>(Copy(presented)));
        await RefreshedAsync(first);
        _users.GetAuthRefreshTokenByHashAsync(Arg.Any<string>()).Returns(Task.FromResult<AuthRefreshToken?>(Copy(presented)));

        var loser = await RefreshedAsync(first);

        _tokens.Count(t => t.RevokedAt == null).Should().Be(1);
        _tokens.Single(t => t.RevokedAt == null).TokenHash.Should().NotBe(presented.TokenHash);
        loser.Should().NotBeNullOrEmpty();
    }

    [Fact]
    public async Task An_unknown_or_expired_token_is_refused_without_touching_any_sign_in()
    {
        var first = await _manager.IssueRefreshTokenAsync(_account.Id, Device);
        _tokens.Single().ExpiresAt = DateTime.UtcNow.AddMinutes(-1);

        (await _manager.RefreshAsync("never-issued", null, Device)).Should().BeNull();
        (await _manager.RefreshAsync(first, null, Device)).Should().BeNull();

        await _users.DidNotReceive().RevokeAuthRefreshTokenFamilyAsync(Arg.Any<Guid>());
    }
}
