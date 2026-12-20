using System.Net;
using System.Text.Json.Nodes;
using Vora.Transcoding.Hosting.Setup;
using Vora.Transcoding.Workers;
using Vora.Worker.Connection;
using Vora.Worker.Setup;
using Vora.Worker.Tests.Connection;

namespace Vora.Worker.Tests.Setup;

public sealed class SetupCommandTests : IDisposable
{
    private static readonly Uri Server = new("http://vora:8080");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-setup-" + Guid.NewGuid().ToString("N"));
    private readonly FakeServer _server = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string SettingsFile => Path.Combine(_root, "worker.json");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private static RunSettings Settings() => new(Server, "token", "gaming-pc", 2, 0, []);

    private Task<ServerCheckResult> CheckAsync() => ServerCheck.RunAsync(Settings(), _server.Open, "1.5.0", ServerCheck.Timeout, Ct);

    private JsonObject Saved() => JsonNode.Parse(File.ReadAllText(SettingsFile))?["Vora"]?.AsObject() ?? throw new InvalidOperationException("no Vora section");

    [Fact]
    public async Task The_check_registers_with_no_gpus_or_slots_and_disconnects()
    {
        var result = await CheckAsync();

        result.Outcome.Should().Be(ServerCheckOutcome.Joined);
        var link = _server.Links.Should().ContainSingle().Subject;
        link.Registrations.Should().ContainSingle().Which.Should().BeEquivalentTo(
            new WorkerRegistration("gaming-pc", "1.5.0", WorkerProtocol.Version, [], [], 0, 0, []));
        link.Stopped.Should().BeTrue();
        link.Disposed.Should().BeTrue();
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, (int)ServerCheckOutcome.WrongToken)]
    [InlineData(HttpStatusCode.Forbidden, (int)ServerCheckOutcome.WrongToken)]
    [InlineData(HttpStatusCode.NotFound, (int)ServerCheckOutcome.WorkersOff)]
    [InlineData(HttpStatusCode.TooManyRequests, (int)ServerCheckOutcome.TooManyTries)]
    [InlineData(HttpStatusCode.BadGateway, (int)ServerCheckOutcome.Unreachable)]
    public async Task Each_answer_at_connect_has_its_own_outcome(HttpStatusCode status, int outcome)
    {
        _server.StartFailure = _ => new HttpRequestException("Response status code does not indicate success.", null, status);

        (await CheckAsync()).Outcome.Should().Be((ServerCheckOutcome)outcome);
    }

    [Fact]
    public async Task A_409_without_the_servers_version_still_names_the_workers()
    {
        _server.StartFailure = _ => new HttpRequestException("Conflict", null, HttpStatusCode.Conflict);

        (await CheckAsync()).Should().Be(new ServerCheckResult(ServerCheckOutcome.OtherVersion, "http://vora:8080/ runs another version of Vora than this worker (1.5.0)."));
    }

    [Fact]
    public async Task A_server_that_cannot_be_reached_is_named_with_the_reason()
    {
        _server.StartFailure = _ => new HttpRequestException("No such host is known. (vora:8080)");

        (await CheckAsync()).Should().Be(new ServerCheckResult(ServerCheckOutcome.Unreachable, "Could not reach http://vora:8080/: No such host is known. (vora:8080)"));
    }

    [Fact]
    public async Task Another_refusal_passes_on_the_servers_reason()
    {
        _server.Answer = _ => WorkerRegistrationResult.Refuse("The worker sent no name.");

        (await CheckAsync()).Should().Be(new ServerCheckResult(ServerCheckOutcome.Refused, "http://vora:8080/ refused this worker: The worker sent no name."));
    }

    [Fact]
    public void Settings_are_written_with_the_token_and_mappings_and_everything_else_kept()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(SettingsFile, """{ "Vora": { "JoinToken": "old", "TempDirectory": "D:\\scratch", "Custom": "kept" }, "Logging": { "x": 1 } }""");

        var write = SettingsWriter.Write(
            SettingsFile,
            ["ServerUrl=http://192.168.1.10:8080", "WorkerName=gaming-pc", "MaxGpuTranscodes=3", "MaxCpuTranscodes=0", @"PathMappings=/media => \\nas\media", "PathMappings=/tv => T:\\"],
            "new-token",
            "HOST");

        write.Should().Be(new SettingsWrite(true, []));
        var vora = Saved();
        vora["ServerUrl"]?.GetValue<string>().Should().Be("http://192.168.1.10:8080");
        vora["JoinToken"]?.GetValue<string>().Should().Be("new-token");
        vora["WorkerName"]?.GetValue<string>().Should().Be("gaming-pc");
        vora["MaxGpuTranscodes"]?.GetValue<string>().Should().Be("3");
        vora["PathMappings"]?.GetValue<string>().Should().Be("/media => \\\\nas\\media\n/tv => T:\\");
        vora["TempDirectory"]?.GetValue<string>().Should().Be(@"D:\scratch");
        vora["Custom"]?.GetValue<string>().Should().Be("kept");
        JsonNode.Parse(File.ReadAllText(SettingsFile))?["Logging"].Should().NotBeNull();
        Directory.GetFiles(_root).Should().ContainSingle("the staging file is moved into place");
    }

    [Fact]
    public void A_blank_token_keeps_the_saved_one_and_an_empty_mappings_line_clears_them()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(SettingsFile, """{ "Vora": { "ServerUrl": "http://vora:8080", "JoinToken": "kept-token", "PathMappings": "/media => M:\\" } }""");

        SettingsWriter.Write(SettingsFile, ["PathMappings="], "  ", "HOST").Written.Should().BeTrue();

        Saved()["JoinToken"]?.GetValue<string>().Should().Be("kept-token");
        Saved()["PathMappings"]?.GetValue<string>().Should().BeEmpty();
    }

    [Fact]
    public void Settings_the_worker_could_not_run_with_are_not_written()
    {
        var write = SettingsWriter.Write(SettingsFile, ["ServerUrl=vora:8080", "MaxGpuTranscodes=two"], "token", "HOST");

        write.Written.Should().BeFalse();
        write.Problems.Should().HaveCount(2);
        write.Problems.Should().Contain(problem => problem.StartsWith("Vora__ServerUrl must be an http:// or https:// address", StringComparison.Ordinal));
        write.Problems.Should().Contain("Vora__MaxGpuTranscodes must be a whole number of 0 or more, not 'two'.");
        File.Exists(SettingsFile).Should().BeFalse();
    }

    [Fact]
    public void A_first_install_needs_the_token()
    {
        var write = SettingsWriter.Write(SettingsFile, ["ServerUrl=http://vora:8080"], null, "HOST");

        write.Written.Should().BeFalse();
        write.Problems.Should().ContainSingle().Which.Should().StartWith("Vora__JoinToken is not set");
    }

    [Fact]
    public void Unknown_keys_and_a_broken_file_are_refused()
    {
        SettingsWriter.Write(SettingsFile, ["JoinToken=on-a-command-line"], null, "HOST").Problems.Should().ContainSingle()
            .Which.Should().StartWith("'JoinToken=on-a-command-line' is not one of ServerUrl, WorkerName");

        Directory.CreateDirectory(_root);
        File.WriteAllText(SettingsFile, "{ not json");
        SettingsWriter.Write(SettingsFile, ["ServerUrl=http://vora:8080"], "token", "HOST").Problems.Should().ContainSingle()
            .Which.Should().Contain("is not valid JSON");
        File.ReadAllText(SettingsFile).Should().Be("{ not json");
    }

    [Theory]
    [InlineData("TrustedInstaller", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464")]
    [InlineData("trustedinstaller", "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464")]
    public void A_service_sid_is_derived_from_the_service_name(string name, string sid)
    {
        ServiceSecurity.ServiceSid(name).Should().Be(sid);
    }

    [Fact]
    public void A_first_install_creates_both_services_and_an_upgrade_reconfigures_them()
    {
        var paths = new ServicePaths(@"C:\Program Files\Vora Worker", @"C:\ProgramData\Vora Worker");
        var workerSid = ServiceSecurity.ServiceSid("VoraWorker");

        var fresh = ServicePlan.Services(paths, workerExists: false, updateExists: false);
        fresh[0].Arguments.Should().Equal(
            "create", "VoraWorker", "binPath=", "\"C:\\Program Files\\Vora Worker\\Vora.Worker.exe\" run", "start=", "delayed-auto",
            "obj=", @"NT SERVICE\VoraWorker", "DisplayName=", "Vora Transcode Worker");
        fresh.Select(command => string.Join(' ', command.Arguments.Take(2))).Should().Equal(
            "create VoraWorker", "description VoraWorker", "failure VoraWorker", "failureflag VoraWorker", "sidtype VoraWorker",
            "create VoraWorkerUpdate", "description VoraWorkerUpdate", "sdset VoraWorkerUpdate");
        fresh[2].Arguments.Should().Equal("failure", "VoraWorker", "reset=", "86400", "actions=", "restart/5000/restart/30000/restart/60000");
        fresh[5].Arguments.Should().Equal(
            "create", "VoraWorkerUpdate", "binPath=",
            "\"C:\\Program Files\\Vora Worker\\updater\\Vora.Updater.exe\" --product worker --updates \"C:\\ProgramData\\Vora Worker\\updates\" --service",
            "start=", "demand", "obj=", "LocalSystem", "DisplayName=", "Vora Transcode Worker Update");
        fresh[7].Arguments[2].Should().Contain($"(A;;CCLCRPLORC;;;{workerSid})").And.StartWith("D:(A;;CCLCSWRPWPDTLOCRRC;;;SY)");

        var upgrade = ServicePlan.Services(paths, workerExists: true, updateExists: true);
        upgrade[0].Arguments.Should().NotContain("obj=", "an upgrade keeps the account the admin chose");
        upgrade.Select(command => command.Arguments[0]).Should().NotContain("create");
    }

    [Fact]
    public void The_data_folder_is_closed_to_users_but_its_logs_can_be_read()
    {
        var paths = new ServicePaths(@"C:\Program Files\Vora Worker", @"C:\ProgramData\Vora Worker");
        var folders = ServicePlan.Folders(paths, "S-1-5-21-1-2-3-1001");

        folders[0].Arguments.Should().Equal(
            @"C:\ProgramData\Vora Worker", "/inheritance:r", "/grant:r",
            "*S-1-5-18:(OI)(CI)F", "*S-1-5-32-544:(OI)(CI)F", $"*{ServiceSecurity.ServiceSid("VoraWorker")}:(OI)(CI)M", "*S-1-5-21-1-2-3-1001:(OI)(CI)M", "/Q");
        folders[1].Arguments.Should().Equal(@"C:\ProgramData\Vora Worker\logs", "/grant", "*S-1-5-32-545:(OI)(CI)RX", "/Q");
        ServicePlan.Folders(paths, null)[0].Arguments.Should().HaveCount(7);
        ServicePlan.StartWorker().AcceptedExitCodes.Should().Equal(0, 1056);
    }

    [Theory]
    [InlineData("check-server", (int)WorkerCommandKind.CheckServer)]
    [InlineData("write-settings", (int)WorkerCommandKind.WriteSettings)]
    [InlineData("install-service", (int)WorkerCommandKind.InstallService)]
    public void The_setup_commands_parse_with_their_settings(string name, int kind)
    {
        var command = WorkerCommandLine.Parse([name, "--Setup:Values=C:\\x.txt"]);

        command.Kind.Should().Be((WorkerCommandKind)kind);
        command.Configuration.Should().Equal("--Setup:Values=C:\\x.txt");
    }
}
