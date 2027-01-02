using Vora.Application.Devices;

namespace Vora.Application.Tests.Devices;

public class DeviceDisplayNameTests
{
    [Theory]
    [InlineData("75S431", "Roku", "TCL Roku TV (75S431)")]
    [InlineData("55R635", "Roku", "TCL Roku TV (55R635)")]
    [InlineData("58R6E", "Roku", "Hisense Roku TV (58R6E)")]
    [InlineData("50R6E3", "Roku", "Hisense Roku TV (50R6E3)")]
    [InlineData("43PFL4962", "Roku", "Philips Roku TV (43PFL4962)")]
    [InlineData("NS-32DR310NA17", "Roku", "Insignia Roku TV (NS-32DR310NA17)")]
    [InlineData("65ZZ9", "Roku", "Roku TV (65ZZ9)")]
    [InlineData("4800X", "Roku", "Roku (4800X)")]
    [InlineData("Roku Ultra", "Roku", "Roku Ultra")]
    [InlineData("75S431", "Android TV", "75S431")]
    [InlineData("iPhone (iPhone16,1)", "iPhone", "iPhone 15 Pro")]
    [InlineData("iPad (iPad14,1)", "iPad", "iPad mini (6th generation)")]
    [InlineData("Mac (iPad8,6)", "Mac", "Mac")]
    [InlineData("Apple TV (AppleTV14,1)", "Apple TV", "Apple TV 4K (3rd generation)")]
    [InlineData("iPhone (iPhone99,1)", "iPhone", "iPhone (iPhone99,1)")]
    [InlineData("Amazon AFTKA", "Fire TV", "Amazon Fire TV Stick 4K Max (1st Gen)")]
    [InlineData("Amazon AFTZZZ9", "Fire TV", "Amazon Fire TV (AFTZZZ9)")]
    [InlineData("Toshiba AFTHA003", "Fire TV", "Toshiba Fire TV (AFTHA003)")]
    [InlineData("Amazon KFTRWI", "Android", "Amazon Fire tablet (KFTRWI)")]
    [InlineData("samsung SM-S928U", "Android", "Samsung Galaxy (SM-S928U)")]
    [InlineData("samsung SM-X710", "Android", "Samsung Galaxy Tab (SM-X710)")]
    [InlineData("NVIDIA SHIELD Android TV", "Android TV", "NVIDIA SHIELD Android TV")]
    [InlineData("Google Pixel 11 Pro XL", "Android", "Google Pixel 11 Pro XL")]
    [InlineData("OnePlus OnePlus 7", "Android", "OnePlus 7")]
    [InlineData("Vora Desktop (Windows)", "Desktop", "Vora Desktop (Windows)")]
    [InlineData("Chrome on Windows", "Browser", "Chrome on Windows")]
    public void A_model_code_becomes_a_name_people_know_and_stays_it(string sent, string type, string expected)
    {
        var name = DeviceDisplayName.For(sent, type);

        name.Should().Be(expected);
        DeviceDisplayName.For(name, type).Should().Be(expected);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void No_name_stays_no_name(string? sent) => DeviceDisplayName.For(sent, "Roku").Should().BeNull();
}
