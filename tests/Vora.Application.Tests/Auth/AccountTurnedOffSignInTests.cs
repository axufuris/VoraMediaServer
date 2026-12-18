using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Auth;
using Vora.Application.Auth.External.Ldap;
using Vora.Application.Email;
using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.AccessTemplates;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Auth;

public class AccountTurnedOffSignInTests
{
    private const string Password = "CorrectHorse12";

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly AuthManager _manager;

    public AccountTurnedOffSignInTests()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { RegistrationMode = RegistrationMode.Simple });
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

    private User Account(bool turnedOff)
    {
        var user = new User
        {
            Email = "sam@example.com",
            DisplayName = "Sam",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(Password),
            DisabledAt = turnedOff ? DateTime.UtcNow : null
        };
        _users.GetUserWithProfilesByEmailAsync(user.Email).Returns(user);
        _users.GetUserByIdAsync(user.Id).Returns(user);
        return user;
    }

    [Fact]
    public async Task A_turned_off_account_with_the_right_password_is_refused_with_a_clear_message()
    {
        Account(turnedOff: true);

        var login = () => _manager.LoginAsync("sam@example.com", Password);

        (await login.Should().ThrowAsync<AccountDisabledException>()).Which.Message.Should().Contain("turned off");
    }

    [Fact]
    public async Task The_sign_in_page_shows_the_refusal_rather_than_a_wrong_password()
    {
        Account(turnedOff: true);
        var directory = Substitute.For<ILdapSignInManager>();

        var result = await new PasswordSignInService(_manager, directory).SignInAsync("sam@example.com", Password, CancellationToken.None);

        result.Outcome.Should().Be(PasswordSignInOutcome.Refused);
        result.Message.Should().Contain("turned off");
    }

    [Fact]
    public async Task A_turned_off_account_never_gets_a_wrong_password_answer_from_its_right_password_check()
    {
        Account(turnedOff: true);

        (await _manager.VerifyCredentialsAsync("sam@example.com", Password)).Should().BeNull();
    }

    [Fact]
    public async Task A_provider_or_paired_sign_in_of_a_turned_off_account_is_refused()
    {
        var user = Account(turnedOff: true);

        (await _manager.SignInExternalAsync(user.Id)).Should().BeNull();
    }

    [Fact]
    public async Task An_account_turned_on_again_signs_in()
    {
        var user = Account(turnedOff: false);

        (await _manager.LoginAsync("sam@example.com", Password)).Should().NotBeNull();
        (await _manager.SignInExternalAsync(user.Id)).Should().NotBeNull();
    }

    [Fact]
    public async Task A_refresh_token_of_a_turned_off_account_is_refused_and_its_family_revoked()
    {
        var user = Account(turnedOff: true);
        var familyId = Guid.NewGuid();
        _users.GetAuthRefreshTokenByHashAsync(Arg.Any<string>()).Returns(new AuthRefreshToken
        {
            FamilyId = familyId,
            UserId = user.Id,
            TokenHash = "hash",
            SecurityStamp = user.SecurityStamp,
            CreatedAt = DateTime.UtcNow,
            ExpiresAt = DateTime.UtcNow.AddDays(1)
        });

        (await _manager.RefreshAsync("token", null, null)).Should().BeNull();

        await _users.Received(1).RevokeAuthRefreshTokenFamilyAsync(familyId);
    }

    [Fact]
    public async Task A_turned_off_account_gets_no_profile_token()
    {
        var user = Account(turnedOff: true);
        var profile = new UserProfile { UserId = user.Id, Name = "Sam", User = user };
        _users.GetProfileWithUserAsync(user.Id, profile.Id).Returns(profile);

        var result = await _manager.GenerateProfileTokenAsync(user.Id, profile.Id);

        result.Token.Should().BeNull();
    }
}
