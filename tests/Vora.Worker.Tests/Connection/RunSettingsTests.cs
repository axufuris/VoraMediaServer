using Microsoft.Extensions.Configuration;
using Vora.Worker.Connection;

namespace Vora.Worker.Tests.Connection;

public class RunSettingsTests
{
    private const string HostName = "pod-7f9c";

    private static RunSettingsReading Read(params (string Key, string? Value)[] settings) =>
        RunSettings.Read(
            new ConfigurationBuilder()
                .AddInMemoryCollection(settings.Select(setting => new KeyValuePair<string, string?>(setting.Key, setting.Value)))
                .Build(),
            HostName);

    private static RunSettings Settings(RunSettingsReading reading)
    {
        reading.Problems.Should().BeEmpty();
        return reading.Settings ?? throw new InvalidOperationException("The settings should have been read.");
    }

    [Fact]
    public void With_only_the_address_and_token_the_rest_are_the_defaults()
    {
        var settings = Settings(Read((RunSettings.ServerUrlKey, "http://vora:8080"), (RunSettings.JoinTokenKey, "secret")));

        settings.ServerUrl.Should().Be(new Uri("http://vora:8080"));
        settings.JoinToken.Should().Be("secret");
        settings.WorkerName.Should().Be(HostName);
        settings.MaxGpuTranscodes.Should().Be(2);
        settings.MaxCpuTranscodes.Should().Be(0);
        settings.PathMappings.Should().BeEmpty();
        settings.HubUrl.Should().Be(new Uri("http://vora:8080/hubs/workers"));
    }

    [Fact]
    public void Every_setting_is_read_and_trimmed()
    {
        var settings = Settings(Read(
            (RunSettings.ServerUrlKey, " https://media.example.com/vora/ "),
            (RunSettings.JoinTokenKey, " secret\n"),
            (RunSettings.WorkerNameKey, " node-a "),
            (RunSettings.MaxGpuTranscodesKey, " 3 "),
            (RunSettings.MaxCpuTranscodesKey, "1"),
            (RunSettings.PathMappingsKey, "/media/movies=>/mnt/movies\r\n\r\n  /media/shows   =>  /mnt/shows  \n")));

        settings.JoinToken.Should().Be("secret");
        settings.WorkerName.Should().Be("node-a");
        settings.MaxGpuTranscodes.Should().Be(3);
        settings.MaxCpuTranscodes.Should().Be(1);
        settings.PathMappings.Should().Equal("/media/movies => /mnt/movies", "/media/shows => /mnt/shows");
        settings.HubUrl.Should().Be(new Uri("https://media.example.com/vora/hubs/workers"));
    }

    [Fact]
    public void Without_the_address_and_token_both_are_named_and_nothing_is_read()
    {
        var reading = Read((RunSettings.ServerUrlKey, "  "));

        reading.Settings.Should().BeNull();
        reading.Problems.Should().Equal(
            "Vora__ServerUrl is not set: the Vora server's address, e.g. http://192.168.1.10:8080.",
            "Vora__JoinToken is not set: the same value as the server's Workers__JoinToken.");
    }

    [Theory]
    [InlineData("vora:8080")]
    [InlineData("ftp://vora")]
    [InlineData("/hubs/workers")]
    public void An_address_that_is_not_http_or_https_is_refused(string url)
    {
        var reading = Read((RunSettings.ServerUrlKey, url), (RunSettings.JoinTokenKey, "secret"));

        reading.Settings.Should().BeNull();
        reading.Problems.Should().Equal($"Vora__ServerUrl must be an http:// or https:// address, e.g. http://192.168.1.10:8080, not '{url}'.");
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("two")]
    [InlineData("1.5")]
    public void A_slot_count_that_is_not_a_whole_number_of_0_or_more_is_refused(string slots)
    {
        var reading = Read((RunSettings.ServerUrlKey, "http://vora:8080"), (RunSettings.JoinTokenKey, "secret"), (RunSettings.MaxCpuTranscodesKey, slots));

        reading.Settings.Should().BeNull();
        reading.Problems.Should().Equal($"Vora__MaxCpuTranscodes must be a whole number of 0 or more, not '{slots}'.");
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("true", true)]
    [InlineData("False", false)]
    public void Listening_to_audiobooks_is_on_unless_it_is_turned_off(string value, bool expected)
    {
        var reading = Read((RunSettings.ServerUrlKey, "http://vora:8080"), (RunSettings.JoinTokenKey, "secret"), (RunSettings.ListenToBooksKey, value));

        reading.Settings!.ListenToBooks.Should().Be(expected);
    }

    [Theory]
    [InlineData("/media")]
    [InlineData("=> /mnt/media")]
    [InlineData("/media =>")]
    public void A_path_mapping_line_without_both_sides_is_refused(string line)
    {
        var reading = Read((RunSettings.ServerUrlKey, "http://vora:8080"), (RunSettings.JoinTokenKey, "secret"), (RunSettings.PathMappingsKey, $"/a => /b\n{line}"));

        reading.Settings.Should().BeNull();
        reading.Problems.Should().Equal($"Vora__PathMappings: '{line.Trim()}' is not 'server path => worker path'.");
    }

    [Fact]
    public void The_guidance_lists_each_problem_and_points_at_the_self_test()
    {
        var guidance = RunSettings.Guidance(["first problem", "second problem"]);

        guidance.Should().StartWith("The run command can't start:");
        guidance.Should().Contain($"  - first problem{Environment.NewLine}  - second problem");
        guidance.Should().EndWith("self-test needs neither: it checks this machine without a server.");
    }
}
