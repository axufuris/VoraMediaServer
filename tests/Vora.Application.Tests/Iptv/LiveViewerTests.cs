using Vora.Application.Iptv;

namespace Vora.Application.Tests.Iptv;

public class LiveViewerTests
{
    private static readonly Guid Profile = Guid.Parse("8e35a9ec-bb9a-4dfa-b687-00833e862cf9");

    [Fact]
    public void Each_device_of_a_profile_is_its_own_viewer()
    {
        LiveViewer.Key(Profile, "roku-living-room").Should().NotBe(LiveViewer.Key(Profile, "shield-bedroom"));
    }

    [Fact]
    public void A_device_is_the_same_viewer_on_every_request()
    {
        LiveViewer.Key(Profile, "roku-living-room").Should().Be(LiveViewer.Key(Profile, " roku-living-room "));
    }

    [Fact]
    public void The_same_device_id_under_two_profiles_is_two_viewers()
    {
        LiveViewer.Key(Profile, "shared-tv").Should().NotBe(LiveViewer.Key(Guid.NewGuid(), "shared-tv"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_request_without_a_device_is_the_profile_as_before(string? deviceId)
    {
        LiveViewer.Key(Profile, deviceId).Should().Be(Profile);
    }
}
