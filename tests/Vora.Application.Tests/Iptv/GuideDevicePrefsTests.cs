using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class GuideDevicePrefsTests
{
    private static readonly Guid A = Guid.NewGuid();
    private static readonly Guid B = Guid.NewGuid();

    [Fact]
    public void The_guides_saved_object_gives_providers_and_hidden_channels()
    {
        var prefs = GuideDevicePrefs.Parse($$"""{"enabledProviders":["{{A}}"],"hiddenChannels":["bbc1"],"regions":[],"hideEmpty":true}""");

        prefs.ShownPlaylists([A, B]).Should().BeEquivalentTo([A]);
        prefs.HiddenChannels.Should().BeEquivalentTo(["bbc1"]);
    }

    [Fact]
    public void An_older_save_is_a_bare_list_of_providers()
    {
        var prefs = GuideDevicePrefs.Parse($"""["{B}"]""");

        prefs.ShownPlaylists([A, B]).Should().BeEquivalentTo([B]);
        prefs.HiddenChannels.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("not json")]
    [InlineData("{\"enabledProviders\":[\"gone\"]}")]
    public void No_save_or_no_known_provider_shows_every_playlist(string? json) =>
        GuideDevicePrefs.Parse(json).ShownPlaylists([A, B]).Should().BeEquivalentTo([A, B]);
}
