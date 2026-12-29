using System.Security.Claims;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Integrations;
using Vora.Application.Users;
using Vora.Domain.Entities.Integrations;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.Integrations;

public class ApiKeyManagerTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly ManualClock _clock = new();
    private readonly IApiKeyRepository _keys = Substitute.For<IApiKeyRepository>();
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly ApiKeyManager _manager;
    private readonly User _account;
    private readonly UserProfile _profile;

    public ApiKeyManagerTests()
    {
        _account = new User { Id = Guid.NewGuid(), Email = "andy@example.test", DisplayName = "Andy", IsAdmin = true };
        _profile = new UserProfile { Id = Guid.NewGuid(), Name = "Andy", UserId = _account.Id, IsAdmin = true, User = _account };
        _users.GetProfileByIdAsync(_profile.Id).Returns(_profile);
        _users.GetUserByIdAsync(_account.Id).Returns(_account);
        _manager = new ApiKeyManager(_keys, _users, _cache, _clock, NullLogger<ApiKeyManager>.Instance);
    }

    private SaveApiKeyRequest Request(params string[] scopes) => new()
    {
        Name = "Home Assistant",
        Scopes = scopes.Length == 0 ? [ApiScopes.ActivityRead] : scopes.ToList(),
        ProfileId = _profile.Id
    };

    private ApiKey StoredKey(string secret, Action<ApiKey>? change = null)
    {
        var key = new ApiKey
        {
            Name = "Home Assistant",
            Prefix = ApiKeyFormat.PrefixOf(secret),
            KeyHash = ApiKeyFormat.Hash(secret),
            Scopes = [ApiScopes.ActivityRead, ApiScopes.LibraryRead],
            ProfileId = _profile.Id,
            Profile = _profile
        };
        change?.Invoke(key);
        _keys.GetByHashAsync(key.KeyHash).Returns(key);
        return key;
    }

    [Fact]
    public async Task A_new_key_is_shown_once_and_only_its_hash_and_prefix_are_stored()
    {
        ApiKey? saved = null;
        await _keys.AddAsync(Arg.Do<ApiKey>(k => saved = k));

        var result = await _manager.CreateAsync(Request(ApiScopes.LibraryRead, ApiScopes.ActivityRead, ApiScopes.ActivityRead));

        result.Value.Should().NotBeNull();
        var secret = result.Value?.Secret ?? string.Empty;
        ApiKeyFormat.LooksLikeKey(secret).Should().BeTrue();
        saved.Should().NotBeNull();
        saved?.KeyHash.Should().Be(ApiKeyFormat.Hash(secret));
        saved?.Prefix.Should().Be(secret[..ApiKeyFormat.PrefixLength]);
        saved?.Scopes.Should().Equal(ApiScopes.ActivityRead, ApiScopes.LibraryRead);
        result.Value?.Key.Prefix.Should().Be(secret[..ApiKeyFormat.PrefixLength]);
    }

    [Fact]
    public async Task Networks_are_stored_masked_and_once()
    {
        ApiKey? saved = null;
        await _keys.AddAsync(Arg.Do<ApiKey>(k => saved = k));
        var request = Request();
        request.AllowedNetworks = ["192.168.1.40/24", "192.168.1.0/24", " 10.0.0.5 ", ""];

        (await _manager.CreateAsync(request)).Error.Should().BeNull();

        saved?.AllowedNetworks.Should().Equal("192.168.1.0/24", "10.0.0.5");
    }

    [Theory]
    [InlineData("", "activity:read", "Give the key a name.")]
    [InlineData("Key", "", "Choose at least one thing the key may do.")]
    [InlineData("Key", "admin:everything", "\"admin:everything\" is not a scope this server knows.")]
    public async Task A_key_needs_a_name_and_known_scopes(string name, string scope, string error)
    {
        var request = Request();
        request.Name = name;
        request.Scopes = scope.Length == 0 ? [] : [scope];

        var result = await _manager.CreateAsync(request);

        result.Error.Should().Be(error);
        await _keys.DidNotReceive().AddAsync(Arg.Any<ApiKey>());
    }

    [Fact]
    public async Task A_bad_network_a_past_expiry_or_a_turned_off_account_is_refused()
    {
        var badNetwork = Request();
        badNetwork.AllowedNetworks = ["my-laptop"];
        (await _manager.CreateAsync(badNetwork)).Error.Should().Contain("\"my-laptop\" is not an IP address");

        var past = Request();
        past.ExpiresAt = _clock.Now.UtcDateTime.AddMinutes(-1);
        (await _manager.CreateAsync(past)).Error.Should().Be("The expiry date has to be in the future.");

        _account.DisabledAt = _clock.Now.UtcDateTime;
        (await _manager.CreateAsync(Request())).Error.Should().Be("That profile's account is turned off.");
    }

    [Fact]
    public async Task An_unknown_profile_is_refused()
    {
        var request = Request();
        request.ProfileId = Guid.NewGuid();

        (await _manager.CreateAsync(request)).Error.Should().Be("Choose the profile the key acts as.");
    }

    [Fact]
    public async Task Editing_a_key_that_already_expired_keeps_working_while_its_expiry_is_unchanged()
    {
        var expired = _clock.Now.UtcDateTime.AddDays(-1);
        var key = new ApiKey { Name = "Old", Scopes = [ApiScopes.ActivityRead], ProfileId = _profile.Id, ExpiresAt = expired, Profile = _profile };
        _keys.GetAsync(key.Id).Returns(key);
        var request = Request();
        request.Name = "Renamed";
        request.ExpiresAt = expired;

        var result = await _manager.UpdateAsync(key.Id, request);

        result.Error.Should().BeNull();
        result.Value?.IsExpired.Should().BeTrue();
        await _keys.Received(1).UpdateAsync(Arg.Is<ApiKey>(k => k.Name == "Renamed"));
    }

    [Fact]
    public async Task A_key_acts_as_its_profile_and_never_as_an_admin()
    {
        var secret = ApiKeyFormat.NewKey();
        var key = StoredKey(secret);

        var check = await _manager.AuthenticateAsync(secret, "192.168.1.5");

        check.IsAccepted.Should().BeTrue();
        var claims = check.Claims;
        claims.Should().Contain(c => c.Type == "sub" && c.Value == _profile.Id.ToString());
        claims.Should().Contain(c => c.Type == "accountId" && c.Value == _account.Id.ToString());
        claims.Should().Contain(c => c.Type == "isAdmin" && c.Value == bool.FalseString);
        claims.Should().NotContain(c => c.Type == "isAdmin" && c.Value == bool.TrueString);
        claims.Should().Contain(c => c.Type == ApiKeyManager.KeyIdClaim && c.Value == key.Id.ToString());
        claims.Where(c => c.Type == ApiKeyManager.ScopeClaim).Select(c => c.Value).Should().BeEquivalentTo([ApiScopes.ActivityRead, ApiScopes.LibraryRead]);
    }

    [Fact]
    public async Task A_restricted_profile_key_carries_the_profile_s_library_limits()
    {
        var library = Guid.NewGuid();
        _profile.HasAllLibraryAccess = false;
        _profile.AllowedLibraryIds = [library];
        var secret = ApiKeyFormat.NewKey();
        StoredKey(secret);

        var check = await _manager.AuthenticateAsync(secret, null);

        check.Claims.Should().Contain(c => c.Type == "hasAllLibraryAccess" && c.Value == bool.FalseString);
        check.Claims.Should().Contain(c => c.Type == "allowedLibrary" && c.Value == library.ToString());
    }

    [Fact]
    public async Task Unknown_expired_outside_and_turned_off_keys_are_refused_with_their_reason()
    {
        (await _manager.AuthenticateAsync("not-a-key", null)).Refusal.Should().Be(ApiKeyRefusal.Unknown);
        (await _manager.AuthenticateAsync(ApiKeyFormat.NewKey(), null)).Refusal.Should().Be(ApiKeyRefusal.Unknown);

        var expired = ApiKeyFormat.NewKey();
        StoredKey(expired, k => k.ExpiresAt = _clock.Now.UtcDateTime);
        (await _manager.AuthenticateAsync(expired, null)).Refusal.Should().Be(ApiKeyRefusal.Expired);

        var fenced = ApiKeyFormat.NewKey();
        StoredKey(fenced, k => k.AllowedNetworks = ["192.168.1.0/24"]);
        (await _manager.AuthenticateAsync(fenced, "203.0.113.4")).Refusal.Should().Be(ApiKeyRefusal.AddressNotAllowed);
        (await _manager.AuthenticateAsync(fenced, "192.168.1.9")).IsAccepted.Should().BeTrue();

        var off = ApiKeyFormat.NewKey();
        StoredKey(off);
        _account.DisabledAt = _clock.Now.UtcDateTime;
        (await _manager.AuthenticateAsync(off, null)).Refusal.Should().Be(ApiKeyRefusal.ProfileUnavailable);
    }

    [Fact]
    public async Task Use_is_recorded_once_a_minute_or_when_the_address_changes()
    {
        var secret = ApiKeyFormat.NewKey();
        var key = StoredKey(secret);

        await _manager.AuthenticateAsync(secret, "192.168.1.5");
        await _manager.AuthenticateAsync(secret, "192.168.1.5");
        await _manager.AuthenticateAsync(secret, "192.168.1.6");

        await _keys.Received(1).MarkUsedAsync(key.Id, Arg.Any<DateTime>(), "192.168.1.5");
        await _keys.Received(1).MarkUsedAsync(key.Id, Arg.Any<DateTime>(), "192.168.1.6");
    }

    [Fact]
    public async Task A_failed_use_record_does_not_refuse_the_key()
    {
        var secret = ApiKeyFormat.NewKey();
        StoredKey(secret);
        _keys.MarkUsedAsync(Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<string?>()).Returns(Task.FromException(new InvalidOperationException("database busy")));

        (await _manager.AuthenticateAsync(secret, null)).IsAccepted.Should().BeTrue();
    }

    [Fact]
    public void Every_scope_is_known_and_described()
    {
        ApiScopes.All.Should().NotBeEmpty();
        ApiScopes.All.Should().OnlyContain(s => ApiScopes.IsKnown(s.Id) && s.Name.Length > 0 && s.Description.Length > 0);
        ApiScopes.IsKnown("admin").Should().BeFalse();
        new Claim(ApiKeyManager.ScopeClaim, "x").Type.Should().Be("apiScope");
    }

    [Fact]
    public async Task Missing_scopes_or_networks_are_a_plain_refusal_not_a_crash()
    {
        var noScopes = Request();
        noScopes.Scopes = null;
        var noNetworks = Request();
        noNetworks.AllowedNetworks = null;
        ApiKey? saved = null;
        await _keys.AddAsync(Arg.Do<ApiKey>(k => saved = k));

        (await _manager.CreateAsync(noScopes)).Error.Should().Be("Choose at least one thing the key may do.");
        var created = await _manager.CreateAsync(noNetworks);

        created.Value.Should().NotBeNull();
        saved?.AllowedNetworks.Should().BeEmpty();
    }

    [Fact]
    public async Task A_paused_key_is_refused_as_paused()
    {
        var secret = ApiKeyFormat.NewKey();
        StoredKey(secret, k => k.IsEnabled = false);

        var check = await _manager.AuthenticateAsync(secret, null);

        check.IsAccepted.Should().BeFalse();
        check.Refusal.Should().Be(ApiKeyRefusal.Paused);
        await _keys.DidNotReceive().MarkUsedAsync(Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<string?>());
    }

    [Fact]
    public async Task Pausing_a_key_is_saved_with_its_other_settings()
    {
        var key = StoredKey(ApiKeyFormat.NewKey());
        _keys.GetAsync(key.Id).Returns(key);
        ApiKey? updated = null;
        await _keys.UpdateAsync(Arg.Do<ApiKey>(k => updated = k));
        var request = Request();
        request.IsEnabled = false;

        (await _manager.UpdateAsync(key.Id, request)).Value.Should().NotBeNull();

        updated?.IsEnabled.Should().BeFalse();
    }

    [Fact]
    public async Task Replacing_a_key_stores_a_new_secret_once_and_keeps_its_settings()
    {
        var old = ApiKeyFormat.NewKey();
        var key = StoredKey(old);
        _keys.GetAsync(key.Id).Returns(key);
        string? hash = null;
        string? prefix = null;
        _keys.ReplaceSecretAsync(key.Id, Arg.Do<string>(p => prefix = p), Arg.Do<string>(h => hash = h), Arg.Is<DateTime?>(e => e == null)).Returns(true);

        var result = await _manager.ReplaceSecretAsync(key.Id);

        var secret = result.Value?.Secret ?? string.Empty;
        ApiKeyFormat.LooksLikeKey(secret).Should().BeTrue();
        secret.Should().NotBe(old);
        hash.Should().Be(ApiKeyFormat.Hash(secret));
        prefix.Should().Be(ApiKeyFormat.PrefixOf(secret));
        await _keys.DidNotReceive().UpdateAsync(Arg.Any<ApiKey>());
        (await _manager.ReplaceSecretAsync(Guid.NewGuid())).NotFound.Should().BeTrue();
    }

    [Fact]
    public async Task An_expired_key_is_replaced_only_with_a_new_expiry_given_in_the_same_call()
    {
        var key = StoredKey(ApiKeyFormat.NewKey(), k => k.ExpiresAt = _clock.Now.UtcDateTime.AddMinutes(-1));
        _keys.GetAsync(key.Id).Returns(key);
        _keys.ReplaceSecretAsync(key.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime?>()).Returns(true);

        var withoutExpiry = await _manager.ReplaceSecretAsync(key.Id);
        var inThePast = await _manager.ReplaceSecretAsync(key.Id, new ReplaceApiKeyRequest { ExpiresAt = _clock.Now.UtcDateTime.AddHours(-1) });

        withoutExpiry.Value.Should().BeNull();
        withoutExpiry.NotFound.Should().BeFalse();
        withoutExpiry.Error.Should().Be(ApiKeyManager.ExpiredReplaceError);
        inThePast.Error.Should().Be(ApiKeyManager.PastExpiryError);
        await _keys.DidNotReceive().ReplaceSecretAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime?>());
        await _keys.DidNotReceive().UpdateAsync(Arg.Any<ApiKey>());

        var newExpiry = _clock.Now.UtcDateTime.AddDays(30);
        var replaced = await _manager.ReplaceSecretAsync(key.Id, new ReplaceApiKeyRequest { ExpiresAt = newExpiry });

        replaced.Value.Should().NotBeNull();
        await _keys.Received(1).ReplaceSecretAsync(key.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Is<DateTime?>(e => e == newExpiry));
        await _keys.DidNotReceive().UpdateAsync(Arg.Any<ApiKey>());
    }

    [Fact]
    public async Task A_key_that_has_not_expired_keeps_its_expiry_unless_a_new_one_is_given()
    {
        var expires = _clock.Now.UtcDateTime.AddDays(3);
        var key = StoredKey(ApiKeyFormat.NewKey(), k => k.ExpiresAt = expires);
        _keys.GetAsync(key.Id).Returns(key);
        _keys.ReplaceSecretAsync(key.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTime?>()).Returns(true);
        var later = _clock.Now.UtcDateTime.AddDays(60);

        (await _manager.ReplaceSecretAsync(key.Id)).Value.Should().NotBeNull();
        (await _manager.ReplaceSecretAsync(key.Id, new ReplaceApiKeyRequest { ExpiresAt = later })).Value.Should().NotBeNull();

        Received.InOrder(() =>
        {
            _keys.ReplaceSecretAsync(key.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Is<DateTime?>(e => e == null));
            _keys.ReplaceSecretAsync(key.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Is<DateTime?>(e => e == later));
        });
    }
}
