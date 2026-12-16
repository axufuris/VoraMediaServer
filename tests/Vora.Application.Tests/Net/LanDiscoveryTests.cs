using System.Text;
using Vora.Application.Net;
using Vora.Application.Settings;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Net;

public class LanDiscoveryTests
{
    [Theory]
    [InlineData("http", "192.168.0.51:8888", "192.168.0.20")]
    [InlineData("http", "10.0.0.4", "10.0.0.9")]
    [InlineData("https", "nas:8080", "192.168.1.5")]
    [InlineData("http", "vora.local:8080", "192.168.1.5")]
    [InlineData("http", "media.home.arpa", "172.17.0.1")]
    public void An_address_typed_on_the_home_network_is_one_apps_there_can_use(string scheme, string host, string remoteIp)
    {
        LocalAddressBook.IsHomeAddress(scheme, host, remoteIp).Should().BeTrue();
    }

    [Theory]
    [InlineData("http", "vora.example.com", "192.168.0.20")]
    [InlineData("http", "192.168.0.51:8888", "203.0.113.4")]
    [InlineData("http", "localhost:8080", "192.168.0.20")]
    [InlineData("http", "127.0.0.1:8080", "192.168.0.20")]
    [InlineData("http", "192.168.0.51:8888", "127.0.0.1")]
    [InlineData("http", "8.8.8.8", "192.168.0.20")]
    [InlineData("ftp", "192.168.0.51", "192.168.0.20")]
    [InlineData("http", "", "192.168.0.20")]
    [InlineData("http", "192.168.0.51", null)]
    public void A_public_name_a_loopback_or_a_visitor_from_outside_is_not_kept(string scheme, string host, string? remoteIp)
    {
        LocalAddressBook.IsHomeAddress(scheme, host, remoteIp).Should().BeFalse();
    }

    [Fact]
    public void The_book_keeps_the_three_most_recent_addresses_newest_first()
    {
        var book = new LocalAddressBook();

        book.Record("http", "192.168.0.51:8888", "192.168.0.20");
        book.Record("http", "nas:8888", "192.168.0.20");
        book.Record("http", "vora.local:8888", "192.168.0.20");
        book.Record("http", "192.168.0.51:8888", "192.168.0.21");
        book.Record("http", "10.0.0.2:8888", "10.0.0.3");
        book.Record("http", "vora.example.com", "192.168.0.20");

        book.Addresses.Should().Equal("http://10.0.0.2:8888", "http://192.168.0.51:8888", "http://vora.local:8888");
    }

    [Theory]
    [InlineData("vora-discover", true)]
    [InlineData("VORA-DISCOVER\n", true)]
    [InlineData("who is there", false)]
    [InlineData("", false)]
    public void Only_the_discovery_request_is_answered(string payload, bool answered)
    {
        LanDiscovery.IsRequest(Encoding.ASCII.GetBytes(payload)).Should().Be(answered);
    }

    [Fact]
    public async Task The_reply_names_the_server_and_where_it_can_be_reached()
    {
        var settings = new ServerSetting { ServerName = "Den", PublicBaseUrl = "https://watch.example.org/" };
        var repo = Substitute.For<ISystemSettingsRepository>();
        repo.GetSettingsAsync().Returns(settings);
        var book = new LocalAddressBook();
        book.Record("http", "192.168.0.51:8888", "192.168.0.20");

        var reply = await new LanDiscoveryManager(repo, book).BuildReplyAsync(8080);

        reply.Should().NotBeNull();
        reply!.Server.Should().Be("vora");
        reply.ServerId.Should().Be(settings.ServerId);
        reply.Name.Should().Be("Den");
        reply.Addresses.Should().Equal("http://192.168.0.51:8888", "https://watch.example.org");
        reply.HttpPort.Should().Be(8080);
        reply.Version.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task With_discovery_turned_off_nothing_is_said()
    {
        var repo = Substitute.For<ISystemSettingsRepository>();
        repo.GetSettingsAsync().Returns(new ServerSetting { LanDiscoveryEnabled = false });

        (await new LanDiscoveryManager(repo, new LocalAddressBook()).BuildReplyAsync(8080)).Should().BeNull();
    }
}
