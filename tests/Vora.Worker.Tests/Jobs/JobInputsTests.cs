using Vora.Transcoding.Workers;
using Vora.Worker.Jobs;

namespace Vora.Worker.Tests.Jobs;

public class JobInputsTests
{
    private static readonly Uri Server = new("http://server.test:8080/");

    private static Uri Address(string path) => new(Server, path.TrimStart('/'));

    [Theory]
    [InlineData("/media/movies/a.mkv", "/media/movies/a.mkv")]
    [InlineData("/data/movies/a.mkv", "/mnt/data/movies/a.mkv")]
    [InlineData("/data/tv/show/a.mkv", "/mnt/tv/show/a.mkv")]
    [InlineData("/database/a.mkv", "/database/a.mkv")]
    [InlineData("/data", "/mnt/data")]
    public void The_longest_mapping_that_covers_the_path_at_a_folder_boundary_wins(string serverPath, string expected)
    {
        IReadOnlyList<string> mappings = ["/data => /mnt/data", "/data/tv/ => /mnt/tv", "broken line"];

        JobInputs.Map(serverPath, mappings, windows: false).Should().Be(expected);
    }

    [Theory]
    [InlineData(@"/media => \\nas\media", @"\\nas\media\movies\a.mkv")]
    [InlineData("/media => //nas/media", @"\\nas\media\movies\a.mkv")]
    [InlineData("/media => D:/Media", @"D:\Media\movies\a.mkv")]
    public void On_windows_a_mapped_path_uses_backslashes(string mapping, string expected)
    {
        JobInputs.Map("/media/movies/a.mkv", [mapping], windows: true).Should().Be(expected);
    }

    [Fact]
    public void On_windows_a_path_no_mapping_covers_is_left_as_the_server_sent_it()
    {
        JobInputs.Map("/media/movies/a.mkv", ["/data => D:/Data"], windows: true).Should().Be("/media/movies/a.mkv");
    }

    [Fact]
    public void A_file_of_the_servers_size_is_read_in_place()
    {
        var input = JobInputs.Resolve(new JobInput("/data/a.mkv", 100, "/api/workers/jobs/x/source"), ["/data => /mnt"], _ => 100, Address, windows: false);

        input.Should().Be(new ResolvedInput("/mnt/a.mkv", false, "/mnt/a.mkv on this worker"));
    }

    [Fact]
    public void A_missing_file_or_one_of_another_size_is_read_from_the_server()
    {
        var missing = JobInputs.Resolve(new JobInput("/data/a.mkv", 100, "/api/workers/jobs/x/source"), [], _ => null, Address);
        var otherSize = JobInputs.Resolve(new JobInput("/data/a.mkv", 100, "/api/workers/jobs/x/source"), [], _ => 99, Address);

        missing.Should().Be(new ResolvedInput("http://server.test:8080/api/workers/jobs/x/source", true, "the server over HTTP (/data/a.mkv is not on this worker)"));
        otherSize.OverHttp.Should().BeTrue();
        otherSize.Description.Should().Contain("is 99 bytes, not 100");
    }

    [Fact]
    public void A_server_that_could_not_measure_its_file_is_always_asked()
    {
        var input = JobInputs.Resolve(new JobInput("/data/a.mkv", -1, "/api/workers/jobs/x/source"), [], _ => -1, Address);

        input.OverHttp.Should().BeTrue();
    }

    [Fact]
    public void The_token_header_goes_before_the_sources_input_only()
    {
        var arguments = new List<string> { "-hwaccel", "cuda", "-ss", "8.000", "-i", "http://s/source", "-isync", "0", "-i", "/sub.idx", "-map", "0:0" };

        var withToken = Vora.Worker.Jobs.FfmpegJobProcesses.WithSourceToken(arguments, "http://s/source", "secret");

        withToken.Should().Equal("-hwaccel", "cuda", "-ss", "8.000", "-headers", $"{WorkerProtocol.JobTokenHeader}: secret\r\n", "-i", "http://s/source", "-isync", "0", "-i", "/sub.idx", "-map", "0:0");
        Vora.Worker.Jobs.FfmpegJobProcesses.Redacted(withToken, "secret").Should().NotContain(argument => argument.Contains("secret", StringComparison.Ordinal));
    }
}
