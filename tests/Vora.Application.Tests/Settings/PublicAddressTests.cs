using FluentAssertions;
using Vora.Application.Settings;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Settings;

public class PublicAddressTests
{
    private const string Origin = "http://192.168.1.10:8080/";

    [Fact]
    public void Remote_access_supplies_the_address_when_nothing_else_is_set()
    {
        var settings = new ServerSetting { EnableRemoteAccess = true, RemoteAccessExternalUrl = "vora.example.com/" };

        PublicAddress.ForSignIn(settings, Origin).Should().Be("https://vora.example.com");
        PublicAddress.ForEmail(settings, Origin).Should().Be("https://vora.example.com");
    }

    [Fact]
    public void Remote_access_is_left_out_while_it_is_off()
    {
        var settings = new ServerSetting { EnableRemoteAccess = false, RemoteAccessExternalUrl = "https://vora.example.com" };

        PublicAddress.ForSignIn(settings, Origin).Should().Be("http://192.168.1.10:8080");
        PublicAddress.ForEmail(settings, Origin).Should().Be("http://192.168.1.10:8080");
        PublicAddress.ForEmail(settings).Should().BeNull();
    }

    [Fact]
    public void An_address_of_their_own_comes_first_for_sign_in_and_email()
    {
        var settings = new ServerSetting
        {
            EnableRemoteAccess = true,
            RemoteAccessExternalUrl = "https://remote.example.com",
            PublicBaseUrl = "https://sign-in.example.com/",
            EmailPublicBaseUrl = "https://mail.example.com/"
        };

        PublicAddress.ForSignIn(settings, Origin).Should().Be("https://sign-in.example.com");
        PublicAddress.ForEmail(settings, Origin).Should().Be("https://mail.example.com");
    }

    [Fact]
    public void Sign_in_and_email_borrow_each_others_address_before_remote_access()
    {
        var signIn = new ServerSetting { EnableRemoteAccess = true, RemoteAccessExternalUrl = "https://remote.example.com", PublicBaseUrl = "https://sign-in.example.com" };
        var email = new ServerSetting { EnableRemoteAccess = true, RemoteAccessExternalUrl = "https://remote.example.com", EmailPublicBaseUrl = "https://mail.example.com" };

        PublicAddress.ForEmail(signIn, Origin).Should().Be("https://sign-in.example.com");
        PublicAddress.ForSignIn(email, Origin).Should().Be("https://mail.example.com");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void A_blank_address_counts_as_none(string? blank)
    {
        var settings = new ServerSetting { EnableRemoteAccess = true, RemoteAccessExternalUrl = blank, PublicBaseUrl = blank, EmailPublicBaseUrl = blank };

        PublicAddress.ForSignIn(settings, Origin).Should().Be("http://192.168.1.10:8080");
        PublicAddress.ForSignIn(null, Origin).Should().Be("http://192.168.1.10:8080");
        PublicAddress.ForEmail(settings).Should().BeNull();
    }

    [Theory]
    [InlineData("vora.example.com", "https://vora.example.com")]
    [InlineData("HTTP://vora.example.com:8080/", "HTTP://vora.example.com:8080")]
    [InlineData("https://vora.example.com/tv/", "https://vora.example.com/tv")]
    public void An_address_without_a_scheme_gets_https(string typed, string expected) =>
        PublicAddress.WithScheme(typed).Should().Be(expected);
}
