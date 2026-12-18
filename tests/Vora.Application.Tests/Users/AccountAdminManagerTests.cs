using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Analysis;
using Vora.Application.Auth;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.Users;

public class AccountAdminManagerTests
{
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly IAuthManager _auth = Substitute.For<IAuthManager>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IUserProfileImageService _images = Substitute.For<IUserProfileImageService>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly ServerSetting _serverSettings = new() { EmailEnabled = true };
    private readonly AccountAdminManager _manager;
    private readonly Guid _adminId = Guid.NewGuid();

    public AccountAdminManagerTests()
    {
        _settings.GetSettingsAsync().Returns(_serverSettings);
        _manager = new AccountAdminManager(_users, _auth, _settings, _images, _notifier, NullLogger<AccountAdminManager>.Instance);
    }

    private User Account()
    {
        var user = new User { Email = "sam@example.com", DisplayName = "Sam" };
        _users.GetUserByIdAsync(user.Id).Returns(user);
        return user;
    }

    [Fact]
    public async Task Turning_an_account_off_stamps_it_signs_it_out_everywhere_and_tells_its_clients()
    {
        var user = Account();
        var stamp = user.SecurityStamp;

        (await _manager.SetDisabledAsync(user.Id, _adminId, true)).Should().Be(AccountActionOutcome.Done);

        user.DisabledAt.Should().NotBeNull();
        user.SecurityStamp.Should().NotBe(stamp);
        await _users.Received(1).UpdateUserAsync(user);
        await _users.Received(1).RevokeAuthRefreshTokensForUserAsync(user.Id);
        await _notifier.Received(1).NotifyUserAccessUpdatedAsync(user.Id);
    }

    [Fact]
    public async Task Turning_an_account_on_again_clears_the_mark()
    {
        var user = Account();
        user.DisabledAt = DateTime.UtcNow;

        (await _manager.SetDisabledAsync(user.Id, _adminId, false)).Should().Be(AccountActionOutcome.Done);

        user.DisabledAt.Should().BeNull();
        await _users.DidNotReceive().RevokeAuthRefreshTokensForUserAsync(user.Id);
    }

    [Fact]
    public async Task Turning_off_an_account_already_off_changes_nothing()
    {
        var user = Account();
        var when = DateTime.UtcNow.AddDays(-3);
        user.DisabledAt = when;

        (await _manager.SetDisabledAsync(user.Id, _adminId, true)).Should().Be(AccountActionOutcome.Done);

        user.DisabledAt.Should().Be(when);
        await _users.DidNotReceive().UpdateUserAsync(Arg.Any<User>());
    }

    [Fact]
    public async Task An_admin_can_neither_turn_off_nor_delete_their_own_account()
    {
        Account();

        (await _manager.SetDisabledAsync(_adminId, _adminId, true)).Should().Be(AccountActionOutcome.OwnAccount);
        (await _manager.DeleteAsync(_adminId, _adminId)).Should().Be(AccountActionOutcome.OwnAccount);

        await _users.DidNotReceive().DeleteUserAsync(Arg.Any<Guid>());
    }

    [Fact]
    public async Task Deleting_an_account_removes_it_and_its_profile_pictures()
    {
        var user = Account();
        _users.GetProfileImageUrlsAsync(user.Id).Returns(new List<string?> { "/api/users/images/a.png", null });
        _users.DeleteUserAsync(user.Id).Returns(true);

        (await _manager.DeleteAsync(user.Id, _adminId)).Should().Be(AccountActionOutcome.Done);

        _images.Received(1).DeleteImage("/api/users/images/a.png");
        _images.Received(1).DeleteImage(null);
        await _notifier.Received(1).NotifyUserAccessUpdatedAsync(user.Id);
    }

    [Fact]
    public async Task Deleting_an_account_that_is_gone_says_so_and_deletes_no_pictures()
    {
        var id = Guid.NewGuid();
        _users.GetProfileImageUrlsAsync(id).Returns(new List<string?> { "/api/users/images/a.png" });
        _users.DeleteUserAsync(id).Returns(false);

        (await _manager.DeleteAsync(id, _adminId)).Should().Be(AccountActionOutcome.NotFound);

        _images.DidNotReceive().DeleteImage(Arg.Any<string?>());
    }

    [Fact]
    public async Task Setting_a_password_gives_a_provider_only_account_one_and_signs_it_out()
    {
        var user = Account();
        user.HasPassword = false;
        var stamp = user.SecurityStamp;

        (await _manager.SetPasswordAsync(user.Id, "a-new-password")).Should().Be(AccountActionOutcome.Done);

        user.HasPassword.Should().BeTrue();
        BCrypt.Net.BCrypt.Verify("a-new-password", user.PasswordHash).Should().BeTrue();
        user.SecurityStamp.Should().NotBe(stamp);
        await _users.Received(1).RevokeAuthRefreshTokensForUserAsync(user.Id);
    }

    [Fact]
    public async Task A_short_password_is_refused()
    {
        var user = Account();

        (await _manager.SetPasswordAsync(user.Id, "short")).Should().Be(AccountActionOutcome.PasswordTooShort);

        await _users.DidNotReceive().UpdateUserAsync(Arg.Any<User>());
    }

    [Fact]
    public async Task A_reset_link_goes_to_the_account_email()
    {
        var user = Account();

        (await _manager.SendPasswordResetAsync(user.Id, "https://vora.test", CancellationToken.None)).Should().Be(AccountActionOutcome.Done);

        await _auth.Received(1).RequestPasswordResetAsync("sam@example.com", "https://vora.test", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Without_email_no_reset_link_is_sent()
    {
        _serverSettings.EmailEnabled = false;
        var user = Account();

        (await _manager.SendPasswordResetAsync(user.Id, "https://vora.test", CancellationToken.None)).Should().Be(AccountActionOutcome.EmailOff);

        await _auth.DidNotReceive().RequestPasswordResetAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
