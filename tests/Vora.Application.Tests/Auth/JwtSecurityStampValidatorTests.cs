using Microsoft.Extensions.Caching.Memory;
using Vora.Application.Auth;
using Vora.Application.Users;

namespace Vora.Application.Tests.Auth;

public class JwtSecurityStampValidatorTests
{
    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly MemoryCache _cache = new(new MemoryCacheOptions());
    private readonly Guid _account = Guid.NewGuid();
    private readonly Guid _profile = Guid.NewGuid();

    private JwtSecurityStampValidator Validator() => new(_users, _cache);

    [Fact]
    public async Task A_token_signed_in_after_a_password_change_is_accepted_at_once()
    {
        _users.GetUserSecurityStampAsync(_account).Returns("before");
        (await Validator().IsStampValidAsync(_account, "before", null, null)).Should().BeTrue();

        _users.GetUserSecurityStampAsync(_account).Returns("after");

        (await Validator().IsStampValidAsync(_account, "after", null, null)).Should().BeTrue();
        (await Validator().IsStampValidAsync(_account, "before", null, null)).Should().BeFalse();
    }

    [Fact]
    public async Task A_profile_token_issued_after_a_profile_edit_is_accepted_at_once()
    {
        _users.GetUserSecurityStampAsync(_account).Returns("account");
        _users.GetProfileSecurityStampAsync(_profile).Returns("before");
        (await Validator().IsStampValidAsync(_account, "account", _profile, "before")).Should().BeTrue();

        _users.GetProfileSecurityStampAsync(_profile).Returns("after");

        (await Validator().IsStampValidAsync(_account, "account", _profile, "after")).Should().BeTrue();
        (await Validator().IsStampValidAsync(_account, "account", _profile, "before")).Should().BeFalse();
    }

    [Fact]
    public async Task A_matching_stamp_is_answered_from_the_cache()
    {
        _users.GetUserSecurityStampAsync(_account).Returns("stamp");

        for (var i = 0; i < 3; i++) (await Validator().IsStampValidAsync(_account, "stamp", null, null)).Should().BeTrue();

        await _users.Received(1).GetUserSecurityStampAsync(_account);
    }

    [Fact]
    public async Task A_missing_account_or_stamp_is_refused()
    {
        _users.GetUserSecurityStampAsync(_account).Returns((string?)null);

        (await Validator().IsStampValidAsync(_account, "stamp", null, null)).Should().BeFalse();
        (await Validator().IsStampValidAsync(_account, "", null, null)).Should().BeFalse();

        _users.GetUserSecurityStampAsync(_account).Returns("stamp");
        (await Validator().IsStampValidAsync(_account, "stamp", _profile, null)).Should().BeFalse();
    }
}
