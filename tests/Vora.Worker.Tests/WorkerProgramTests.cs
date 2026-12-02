using Microsoft.Extensions.Configuration;

namespace Vora.Worker.Tests;

public class WorkerProgramTests
{
    private readonly StringWriter _output = new();
    private readonly StringWriter _errors = new();

    private Task<int> RunAsync(params string[] args) => WorkerProgram.RunAsync(args, _output, _errors);

    [Fact]
    public async Task Version_prints_the_worker_version_and_succeeds()
    {
        var exitCode = await RunAsync("--version");

        exitCode.Should().Be(0);
        _output.ToString().Should().StartWith($"Vora transcode worker {WorkerVersion.Current.Version}");
        _errors.ToString().Should().BeEmpty();
    }

    [Fact]
    public async Task Help_prints_the_usage_and_succeeds()
    {
        var exitCode = await RunAsync("--help");

        exitCode.Should().Be(0);
        _output.ToString().Should().Contain("Usage: Vora.Worker <command> [options]");
    }

    [Fact]
    public async Task Run_without_a_server_address_or_join_token_says_what_to_set_and_exits_2()
    {
        var exitCode = await RunAsync("run", "--Vora:ServerUrl=", "--Vora:JoinToken=");

        exitCode.Should().Be(WorkerProgram.Misused);
        var errors = _errors.ToString();
        errors.Should().StartWith("The run command can't start:");
        errors.Should().Contain("Vora__ServerUrl is not set: the Vora server's address, e.g. http://192.168.1.10:8080.");
        errors.Should().Contain("Vora__JoinToken is not set: the same value as the server's Workers__JoinToken.");
        errors.Should().Contain("The server must have Workers__Enabled=true and the same Workers__JoinToken.");
        errors.Should().Contain("self-test needs neither");
        _output.ToString().Should().BeEmpty();
    }

    [Fact]
    public async Task Run_with_a_setting_it_cannot_read_names_it_and_exits_2_before_testing_anything()
    {
        var exitCode = await RunAsync(
            "run",
            "--Vora:ServerUrl=vora:8080",
            "--Vora:JoinToken=secret",
            "--Vora:MaxGpuTranscodes=two",
            "--Vora:PathMappings=/media");

        exitCode.Should().Be(WorkerProgram.Misused);
        var errors = _errors.ToString();
        errors.Should().Contain("Vora__ServerUrl must be an http:// or https:// address, e.g. http://192.168.1.10:8080, not 'vora:8080'.");
        errors.Should().Contain("Vora__MaxGpuTranscodes must be a whole number of 0 or more, not 'two'.");
        errors.Should().Contain("Vora__PathMappings: '/media' is not 'server path => worker path'.");
        errors.Should().NotContain("secret");
        errors.Should().NotContain("Vora__JoinToken is not set");
    }

    [Fact]
    public async Task Any_other_command_prints_the_usage_and_fails()
    {
        var exitCode = await RunAsync("serve");

        exitCode.Should().Be(WorkerProgram.Misused);
        _errors.ToString().Should().StartWith("Unknown command: serve");
        _errors.ToString().Should().Contain("Usage: Vora.Worker <command> [options]");
        _output.ToString().Should().BeEmpty();
    }

    [Fact]
    public void The_version_comes_from_the_informational_version()
    {
        WorkerVersion.Parse("1.4.0+34f5ab3").Should().Be(new WorkerVersion("1.4.0", "34f5ab3"));
        WorkerVersion.Parse("1.5.0-beta.1+local").Should().Be(new WorkerVersion("1.5.0-beta.1", null));
        WorkerVersion.Parse("1.4.0").Should().Be(new WorkerVersion("1.4.0", null));
        WorkerVersion.Parse(null).Should().Be(new WorkerVersion("unknown", null));
        new WorkerVersion("1.4.0", "34f5ab3").Describe().Should().Be("Vora transcode worker 1.4.0 (commit 34f5ab3)");
    }

    [Fact]
    public void The_temp_folder_is_the_setting_or_vora_worker_in_the_system_temp_folder()
    {
        WorkerSettings.From(Configuration(null)).TempDirectory.Should().Be(Path.Combine(Path.GetTempPath(), "vora-worker"));
        WorkerSettings.From(Configuration("  ")).TempDirectory.Should().Be(Path.Combine(Path.GetTempPath(), "vora-worker"));
        WorkerSettings.From(Configuration("/scratch/vora")).TempDirectory.Should().Be("/scratch/vora");
    }

    private static IConfiguration Configuration(string? tempDirectory) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [WorkerSettings.TempDirectoryKey] = tempDirectory })
            .Build();
}
