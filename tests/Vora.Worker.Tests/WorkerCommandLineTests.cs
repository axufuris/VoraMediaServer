namespace Vora.Worker.Tests;

public class WorkerCommandLineTests
{
    [Theory]
    [InlineData(new[] { "self-test" }, "SelfTest", false)]
    [InlineData(new[] { "self-test", "--json" }, "SelfTest", true)]
    [InlineData(new[] { "--json", "self-test" }, "SelfTest", true)]
    [InlineData(new[] { "--version" }, "Version", false)]
    [InlineData(new[] { "run" }, "Run", false)]
    [InlineData(new[] { "--help" }, "Help", false)]
    [InlineData(new[] { "-h" }, "Help", false)]
    public void Known_commands_and_options_are_read(string[] args, string kind, bool json)
    {
        var command = WorkerCommandLine.Parse(args);

        command.Kind.ToString().Should().Be(kind);
        command.Json.Should().Be(json);
        command.Problem.Should().BeNull();
    }

    [Theory]
    [InlineData(new string[0], "No command given.")]
    [InlineData(new[] { "transcode" }, "Unknown command: transcode")]
    [InlineData(new[] { "self-test", "now" }, "Unexpected argument: now")]
    [InlineData(new[] { "self-test", "--verbose" }, "Unknown option: --verbose")]
    [InlineData(new[] { "self-test", "-v" }, "Unknown option: -v")]
    [InlineData(new[] { "--json" }, "No command given.")]
    public void Anything_else_is_refused_with_the_reason(string[] args, string problem)
    {
        var command = WorkerCommandLine.Parse(args);

        command.Kind.Should().Be(WorkerCommandKind.Invalid);
        command.Problem.Should().Be(problem);
    }

    [Fact]
    public void Settings_on_the_command_line_go_to_the_configuration_and_not_the_command()
    {
        var command = WorkerCommandLine.Parse(["--Vora:TempDirectory=/scratch", "self-test", "--Logging:LogLevel:Default=Information"]);

        command.Kind.Should().Be(WorkerCommandKind.SelfTest);
        command.Configuration.Should().Equal("--Vora:TempDirectory=/scratch", "--Logging:LogLevel:Default=Information");
    }

    [Fact]
    public void A_bare_equals_sign_is_not_a_setting()
    {
        WorkerCommandLine.Parse(["self-test", "--=x"]).Problem.Should().Be("Unknown option: --=x");
    }
}
