using System.Text;
using Vora.Application.Iptv;
using Vora.Application.Iptv.Dtos;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Iptv;

public class ChannelNumbersAndLogosTests
{
    private static readonly Uri Device = new("http://192.168.1.50");

    [Theory]
    [InlineData("2.1", "2.1")]
    [InlineData(" 7 ", "7")]
    [InlineData("105", "105")]
    [InlineData("02-1", "2.1")]
    [InlineData("4.10", "4.10")]
    [InlineData("abc", null)]
    [InlineData("2.1.3", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void A_channel_number_is_kept_only_when_it_is_a_number_or_a_subchannel(string? raw, string? expected)
    {
        ChannelNumbers.Clean(raw).Should().Be(expected);
    }

    [Fact]
    public void Channels_are_ordered_by_number_part_by_part_then_unnumbered_ones_by_name()
    {
        static IptvChannel Channel(string? number, string name) => new() { ExternalChannelId = name, ChannelNumber = number, Name = name, StreamUrl = "http://x/" + name };

        var ordered = new[]
        {
            Channel("10", "Ten"), Channel("2.10", "Two ten"), Channel("2.2", "Two two"), Channel(null, "Zed"),
            Channel("2.1", "Two one"), Channel("4.1", "Four one"), Channel(null, "alpha"), Channel("2", "Two"),
        }.InGuideOrder().Select(c => c.Name);

        ordered.Should().Equal("Two", "Two one", "Two two", "Two ten", "Four one", "Ten", "alpha", "Zed");
    }

    [Fact]
    public void A_tuner_lineup_gives_each_channel_its_guide_number_and_whether_it_is_hd()
    {
        var channels = HdHomeRunParser.ParseLineup(HdHomeRunFixtures.Lineup, Guid.NewGuid(), Device);

        var cbs = channels.Single(c => c.ExternalChannelId == "2.1");
        (cbs.ChannelNumber, cbs.Resolution).Should().Be(("2.1", "HD"));
        var unnamed = channels.Single(c => c.ExternalChannelId == "11.1");
        (unnamed.ChannelNumber, unnamed.Resolution).Should().Be(("11.1", "SD"));
    }

    [Fact]
    public void An_m3u_channel_takes_its_number_from_tvg_chno()
    {
        const string m3u = "#EXTM3U\n#EXTINF:-1 tvg-id=\"cnn.us\" tvg-chno=\"105\" tvg-name=\"CNN\",CNN\nhttp://example.com/cnn.ts\n#EXTINF:-1 tvg-id=\"bbc.uk\",BBC\nhttp://example.com/bbc.ts";

        var channels = M3uChannelParser.Parse(m3u, Guid.NewGuid());

        channels.Select(c => c.ChannelNumber).Should().Equal("105", null);
    }

    [Fact]
    public void An_xtream_channel_takes_its_number_from_num()
    {
        var channels = XtreamParser.ParseLiveStreams(XtreamFixtures.LiveStreams, Guid.NewGuid(), IptvChannelKind.Tv, XtreamParser.ParseCategories(XtreamFixtures.Categories), "m3u8");

        channels.Single(c => c.Name == "Sky News").ChannelNumber.Should().Be("3");
    }

    private static string Feed(string channels, params (string Channel, string Title)[] programmes)
    {
        var start = DateTime.UtcNow.AddHours(1);
        var builder = new StringBuilder("<?xml version=\"1.0\"?><tv>").Append(channels);
        foreach (var (channel, title) in programmes)
        {
            builder.Append($"<programme start=\"{start:yyyyMMddHHmmss} +0000\" stop=\"{start.AddHours(1):yyyyMMddHHmmss} +0000\" channel=\"{channel}\"><title>{title}</title></programme>");
        }
        return builder.Append("</tv>").ToString();
    }

    private static async Task<Dictionary<string, string>> IconsAsync(string xml, List<IptvChannel> channels, IReadOnlySet<Guid>? tuners = null)
    {
        var icons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var parsed = new Dictionary<string, List<IptvProgramDto>>(StringComparer.OrdinalIgnoreCase);
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        await XmlTvParser.ParseAsync(stream, channels, parsed, DateTime.UtcNow.AddDays(-1), DateTime.UtcNow.AddDays(7), TestContext.Current.CancellationToken, tuners, icons);
        return icons;
    }

    [Fact]
    public async Task A_guide_channels_icon_becomes_the_logo_of_the_channel_it_matches_by_id()
    {
        var xml = Feed(
            "<channel id=\"cnn.us\"><display-name>CNN</display-name><icon src=\"https://logos.example.com/cnn.png\"/></channel>"
            + "<channel id=\"elsewhere\"><icon src=\"https://logos.example.com/other.png\"/></channel>"
            + "<channel id=\"bbc.uk\"><icon src=\"file:///etc/passwd\"/></channel>",
            ("cnn.us", "News"));
        var playlist = Guid.NewGuid();

        var icons = await IconsAsync(xml, [
            new() { ExternalChannelId = "cnn.us", Name = "CNN", StreamUrl = "http://x/cnn", PlaylistId = playlist },
            new() { ExternalChannelId = "bbc.uk", Name = "BBC", StreamUrl = "http://x/bbc", PlaylistId = playlist }]);

        icons.Should().Equal(new Dictionary<string, string> { ["cnn.us"] = "https://logos.example.com/cnn.png" });
    }

    [Fact]
    public async Task A_tuner_channel_gets_the_icon_of_the_guide_channel_found_by_its_number()
    {
        var tuner = Guid.NewGuid();
        var xml = Feed(
            "<channel id=\"US-12345\"><display-name>2.1 KTVIDT</display-name><display-name>FOX</display-name><icon src=\"https://img.hdhomerun.com/channels/fox.png\"/></channel>",
            ("US-12345", "FOX 2 News"));

        var icons = await IconsAsync(xml, [new() { ExternalChannelId = "2.1", Name = "KTVI-DT", StreamUrl = "http://192.168.1.50:5004/auto/v2.1", PlaylistId = tuner }], new HashSet<Guid> { tuner });

        icons.Should().Equal(new Dictionary<string, string> { ["2.1"] = "https://img.hdhomerun.com/channels/fox.png" });
    }

    [Fact]
    public void Clients_get_channels_in_number_order_with_the_guides_logo_where_the_source_has_none()
    {
        var playlist = new IptvPlaylist { Name = "Antenna", SourceType = IptvSourceType.HdHomeRun, ServerUrl = "http://192.168.1.50" };
        playlist.Channels.Add(new IptvChannel { ExternalChannelId = "4.1", ChannelNumber = "4.1", Name = "KMOV", StreamUrl = "http://x/4.1", PlaylistId = playlist.Id });
        playlist.Channels.Add(new IptvChannel { ExternalChannelId = "2.1", ChannelNumber = "2.1", Name = "KTVI", StreamUrl = "http://x/2.1", PlaylistId = playlist.Id, LogoUrl = "http://own.example.com/ktvi.png" });
        playlist.Channels.Add(new IptvChannel { ExternalChannelId = "2.2", ChannelNumber = "2.2", Name = "Antenna", StreamUrl = "http://x/2.2", PlaylistId = playlist.Id });
        var guideLogos = new Dictionary<string, string> { ["2.1"] = "https://guide.example.com/fox.png", ["4.1"] = "https://guide.example.com/cbs.png" };

        var view = IptvPlaylistView.ForClient(playlist, id => guideLogos.GetValueOrDefault(id));

        view.Channels.Select(c => (c.ChannelNumber, c.LogoUrl)).Should().Equal(
            ("2.1", "http://own.example.com/ktvi.png"),
            ("2.2", null),
            ("4.1", "https://guide.example.com/cbs.png"));
    }
}
