using Vora.Application.Streaming;
using Vora.Domain.Entities.Users;

namespace Vora.Application.Tests.Streaming;

public class DolbyVisionDeliveryTests
{
    [Fact]
    public void A_client_that_reports_no_profiles_is_taken_to_decode_5_and_8()
    {
        var client = new ClientDevice();

        DolbyVisionDelivery.Decodes(client, "DoVi", 5).Should().BeTrue();
        DolbyVisionDelivery.Decodes(client, "DoVi/HDR10", 8).Should().BeTrue();
        DolbyVisionDelivery.Decodes(client, "DoVi/HDR10", 7).Should().BeFalse();
    }

    [Fact]
    public void A_client_decodes_only_the_profiles_it_reports()
    {
        var client = new ClientDevice { DolbyVisionProfiles = [5, 7, 8] };

        DolbyVisionDelivery.Decodes(client, "DoVi/HDR10", 7).Should().BeTrue();
        DolbyVisionDelivery.Decodes(new ClientDevice { DolbyVisionProfiles = [8] }, "DoVi", 5).Should().BeFalse();
    }

    [Theory]
    [InlineData("DoVi", 5)]
    [InlineData("DoVi/HDR10", 8)]
    [InlineData("DoVi/HLG", 8)]
    public void An_unknown_profile_is_read_from_the_label(string hdrType, int profile)
    {
        DolbyVisionDelivery.ProfileOf(hdrType, null).Should().Be(profile);
    }

    [Fact]
    public void A_picture_without_dolby_vision_has_no_profile()
    {
        DolbyVisionDelivery.ProfileOf("HDR10", 8).Should().BeNull();
        DolbyVisionDelivery.Decodes(new ClientDevice(), "HDR10", null).Should().BeFalse();
    }

    [Theory]
    [InlineData("DoVi/HDR10", true, "DoVi/HDR10")]
    [InlineData("DoVi/HDR10", false, "HDR10")]
    [InlineData("DoVi/HDR10Plus", false, "HDR10Plus")]
    [InlineData("DoVi/HLG", false, "HLG")]
    [InlineData("HDR10", false, "HDR10")]
    [InlineData(null, false, "SDR")]
    public void What_reaches_the_screen_is_the_picture_underneath_when_dolby_vision_is_not_shown(string? hdrType, bool showsDolbyVision, string expected)
    {
        DolbyVisionDelivery.Delivered(hdrType, showsDolbyVision).Should().Be(expected);
    }
}
