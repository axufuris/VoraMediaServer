using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Vora.Api.Authentication;
using Vora.Application.Integrations;
using Vora.Application.Users.AccessHours;

namespace Vora.Api.Tests;

public class HttpLinkViewerTests
{
    private readonly Guid _profile = Guid.NewGuid();
    private readonly IProfileHours _hours = Substitute.For<IProfileHours>();
    private readonly HttpContextAccessor _accessor = new();

    private HttpLinkViewer Viewer(params Claim[] claims)
    {
        _accessor.HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, claims.Length > 0 ? "test" : null)) };
        return new HttpLinkViewer(_accessor, _hours);
    }

    private Claim[] SignedIn(params Claim[] more) => [new("sub", _profile.ToString()), new("accountId", Guid.NewGuid().ToString()), .. more];

    [Fact]
    public void A_link_is_for_the_signed_in_profile_but_an_api_keys_link_is_for_none()
    {
        Viewer(SignedIn()).ProfileId.Should().Be(_profile);
        Viewer(SignedIn(new Claim(ApiKeyManager.KeyIdClaim, Guid.NewGuid().ToString()))).ProfileId.Should().BeNull();
        Viewer().ProfileId.Should().BeNull();
    }

    [Fact]
    public void Links_made_while_answering_a_link_are_for_the_same_profile()
    {
        var viewer = Viewer();

        viewer.Admits(_profile).Should().BeTrue();

        viewer.ProfileId.Should().Be(_profile);
    }

    [Fact]
    public void A_link_ends_with_the_hours()
    {
        _hours.ClosedLongerThan(_profile, HttpLinkViewer.Grace).Returns(true);

        Viewer().Admits(_profile).Should().BeFalse();
    }
}
