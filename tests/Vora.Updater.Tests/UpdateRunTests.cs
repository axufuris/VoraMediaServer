using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using Vora.Transcoding.Updates;

namespace Vora.Updater.Tests;

public sealed class UpdateRunTests : IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 16, 18, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RecordingLauncher : IInstallerLauncher
    {
        public List<(string Installer, string LogFile, byte[] Bytes)> Launches { get; } = [];

        public void Launch(string installer, string logFile) => Launches.Add((installer, logFile, File.ReadAllBytes(installer)));
    }

    private readonly string _root = Path.Combine(Path.GetTempPath(), "vora-updater-" + Guid.NewGuid().ToString("N"));
    private readonly TestSigner _signer = new();
    private readonly Clock _clock = new();
    private readonly RecordingLauncher _launcher = new();

    public UpdateRunTests()
    {
        Directory.CreateDirectory(Updates);
    }

    public void Dispose()
    {
        _signer.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Updates => Path.Combine(_root, "updates");

    private string WorkRoot => Path.Combine(_root, "work");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private UpdaterOptions Options(string product, string running = "1.4.0") =>
        new(product, Updates, WorkRoot, running, _signer.PublicKey, SecureWorkFolders: false);

    private (UpdateRun Run, UpdaterLog Log) Run(string product, string running = "1.4.0")
    {
        var log = new UpdaterLog(null, _clock);
        return (new UpdateRun(Options(product, running), _launcher, log, _clock), log);
    }

    private byte[] Stage(UpdateRequest? request, UpdateManifest manifest, byte[] installer)
    {
        if (request is not null) File.WriteAllBytes(Path.Combine(Updates, UpdateRequest.FileName), request.ToJson());
        var json = manifest.ToJson();
        File.WriteAllBytes(Path.Combine(Updates, UpdateProducts.ManifestName(manifest.Product)), json);
        File.WriteAllBytes(Path.Combine(Updates, UpdateProducts.SignatureName(manifest.Product)), _signer.Sign(json));
        File.WriteAllBytes(Path.Combine(Updates, manifest.File), installer);
        return installer;
    }

    private byte[] StageWorker(string version, string? requested = null)
    {
        var installer = TestSigner.InstallerBytes($"worker {version}");
        return Stage(new UpdateRequest(UpdateProducts.Worker, requested ?? version), TestSigner.ManifestFor(UpdateProducts.Worker, version, installer), installer);
    }

    [Fact]
    public async Task A_signed_worker_update_is_copied_checked_and_started_from_the_work_folder()
    {
        var installer = StageWorker("1.3.0");
        var (run, log) = Run(UpdateProducts.Worker, running: "1.4.0");

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Started);

        var launch = _launcher.Launches.Should().ContainSingle().Subject;
        var work = Path.Combine(WorkRoot, "20261216-180000-000-1.3.0");
        launch.Installer.Should().Be(Path.Combine(work, "Vora-Worker-Setup-1.3.0.exe"));
        launch.LogFile.Should().Be(Path.Combine(work, UpdateRun.InstallLogName));
        launch.Bytes.Should().Equal(installer);
        File.Exists(Path.Combine(work, "update-manifest-worker.json")).Should().BeTrue();
        File.Exists(Path.Combine(work, "update-manifest-worker.json.sig")).Should().BeTrue();
        File.Exists(Path.Combine(Updates, UpdateRequest.FileName)).Should().BeFalse("a request is used once");
        log.Lines.Should().HaveCount(2);
        log.Lines[^1].Should().Be($"2026-12-16 18:00:00Z Started Vora-Worker-Setup-1.3.0.exe; its log is {launch.LogFile}.");
    }

    [Fact]
    public async Task A_newer_server_release_is_started_and_an_older_one_is_not()
    {
        var installer = TestSigner.InstallerBytes("server 1.5.0");
        Stage(new UpdateRequest(UpdateProducts.Server, "1.5.0"), TestSigner.ManifestFor(UpdateProducts.Server, "1.5.0", installer), installer);
        (await Run(UpdateProducts.Server).Run.RunAsync(Ct)).Should().Be(UpdateRun.Started);

        _launcher.Launches.Clear();
        var older = TestSigner.InstallerBytes("server 1.3.0");
        Stage(new UpdateRequest(UpdateProducts.Server, "1.3.0"), TestSigner.ManifestFor(UpdateProducts.Server, "1.3.0", older), older);
        var (run, log) = Run(UpdateProducts.Server);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        _launcher.Launches.Should().BeEmpty();
        log.Lines[^1].Should().EndWith("Refused: Version 1.3.0 is not newer than the installed 1.4.0.");
    }

    [Fact]
    public async Task Nothing_is_started_without_a_request()
    {
        var (run, log) = Run(UpdateProducts.Worker);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        _launcher.Launches.Should().BeEmpty();
        log.Lines.Should().ContainSingle().Which.Should().EndWith($"Refused: There is no request.json in {Updates}.");
    }

    [Fact]
    public async Task A_request_for_the_other_product_is_refused()
    {
        StageWorker("1.5.0");
        var (run, log) = Run(UpdateProducts.Server);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        _launcher.Launches.Should().BeEmpty();
        log.Lines[^1].Should().EndWith("Refused: The request is for the worker; this updater installs the server.");
    }

    [Fact]
    public async Task An_installer_that_is_not_the_one_the_manifest_signed_is_never_started()
    {
        StageWorker("1.5.0");
        File.WriteAllBytes(Path.Combine(Updates, "Vora-Worker-Setup-1.5.0.exe"), TestSigner.InstallerBytes("worker 1.5.X"));
        var (run, log) = Run(UpdateProducts.Worker);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        _launcher.Launches.Should().BeEmpty();
        log.Lines[^1].Should().EndWith("Refused: The SHA-256 of Vora-Worker-Setup-1.5.0.exe does not match the manifest.");
    }

    [Fact]
    public async Task An_installer_larger_than_the_manifest_says_is_not_copied_past_its_size()
    {
        StageWorker("1.5.0");
        File.WriteAllBytes(Path.Combine(Updates, "Vora-Worker-Setup-1.5.0.exe"), new byte[64 * 1024 * 1024]);
        var (run, log) = Run(UpdateProducts.Worker);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        _launcher.Launches.Should().BeEmpty();
        log.Lines[^1].Should().Contain("is larger than the 12 bytes the manifest gives.");
    }

    [Fact]
    public async Task A_manifest_for_another_version_than_the_request_is_refused()
    {
        var installer = TestSigner.InstallerBytes("server 1.5.0");
        Stage(new UpdateRequest(UpdateProducts.Server, "1.6.0"), TestSigner.ManifestFor(UpdateProducts.Server, "1.5.0", installer), installer);
        var (run, log) = Run(UpdateProducts.Server);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        log.Lines[^1].Should().EndWith("Refused: The manifest is version 1.5.0, not 1.6.0 as asked.");
    }

    [Fact]
    public async Task A_signature_from_another_key_is_refused()
    {
        StageWorker("1.5.0");
        using var stranger = new TestSigner();
        var json = File.ReadAllBytes(Path.Combine(Updates, "update-manifest-worker.json"));
        File.WriteAllBytes(Path.Combine(Updates, "update-manifest-worker.json.sig"), stranger.Sign(json));
        var (run, log) = Run(UpdateProducts.Worker);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        _launcher.Launches.Should().BeEmpty();
        log.Lines[^1].Should().EndWith("Refused: The manifest's signature does not match Vora's update key.");
    }

    [Fact]
    public async Task A_missing_signature_is_refused()
    {
        StageWorker("1.5.0");
        File.Delete(Path.Combine(Updates, "update-manifest-worker.json.sig"));
        var (run, log) = Run(UpdateProducts.Worker);

        (await run.RunAsync(Ct)).Should().Be(UpdateRun.Refused);
        log.Lines[^1].Should().Contain("Refused: Could not read").And.Contain("update-manifest-worker.json.sig");
    }

    [Fact]
    public async Task Only_the_last_three_update_folders_are_kept()
    {
        for (var i = 0; i < 5; i++)
        {
            StageWorker("1.5.0");
            (await Run(UpdateProducts.Worker).Run.RunAsync(Ct)).Should().Be(UpdateRun.Started);
            _clock.Now = _clock.Now.AddMinutes(1);
        }

        Directory.GetDirectories(WorkRoot).Select(Path.GetFileName).Should().BeEquivalentTo(
            "20261216-180200-000-1.5.0", "20261216-180300-000-1.5.0", "20261216-180400-000-1.5.0");
    }

    [Fact]
    public async Task Earlier_update_folders_keep_their_logs_but_not_their_installers()
    {
        for (var i = 0; i < 2; i++)
        {
            StageWorker("1.5.0");
            (await Run(UpdateProducts.Worker).Run.RunAsync(Ct)).Should().Be(UpdateRun.Started);
            File.WriteAllText(Path.Combine(WorkRoot, $"20261216-18{i:00}00-000-1.5.0", UpdateRun.InstallLogName), "log");
            _clock.Now = _clock.Now.AddMinutes(1);
        }

        var earlier = Path.Combine(WorkRoot, "20261216-180000-000-1.5.0");
        File.Exists(Path.Combine(earlier, "Vora-Worker-Setup-1.5.0.exe")).Should().BeFalse();
        File.Exists(Path.Combine(earlier, UpdateRun.InstallLogName)).Should().BeTrue();
        File.Exists(Path.Combine(WorkRoot, "20261216-180100-000-1.5.0", "Vora-Worker-Setup-1.5.0.exe")).Should().BeTrue("the running update's installer stays");
    }

    [Fact]
    public void The_installer_runs_silently_without_a_restart_and_logs_to_the_given_file()
    {
        ProcessInstallerLauncher.Arguments(@"C:\Windows\SystemTemp\VoraUpdate\x\install.log").Should().Equal(
            "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", @"/LOG=C:\Windows\SystemTemp\VoraUpdate\x\install.log");
    }

    [Fact]
    public void The_command_line_needs_a_known_product_and_a_full_updates_path()
    {
        var updates = Path.Combine(_root, "updates");
        var parsed = UpdaterCommandLine.Parse(["--product", "worker", "--updates", updates, "--service"]);
        parsed.Error.Should().BeNull();
        parsed.AsService.Should().BeTrue();
        parsed.Options.Should().NotBeNull();
        parsed.Options?.ServiceName.Should().Be("VoraWorkerUpdate");
        parsed.Options?.WorkRoot.Should().Be(Path.Combine(Path.GetTempPath(), "VoraWorkerUpdate"));
        parsed.Options?.SecureWorkFolders.Should().BeTrue();
        parsed.Options?.PublicKey.Should().Be(UpdateSignature.VoraPublicKey);

        var console = UpdaterCommandLine.Parse(["--product", "server", "--updates", updates, "--work", WorkRoot]);
        console.Options?.ServiceName.Should().Be("VoraUpdate");
        console.Options?.WorkRoot.Should().Be(WorkRoot);
        console.Options?.SecureWorkFolders.Should().BeFalse();

        UpdaterCommandLine.Parse(["--product", "tools", "--updates", updates]).Error.Should().Be("--product must be server or worker.");
        UpdaterCommandLine.Parse(["--product", "worker", "--updates", "updates"]).Error.Should().Be("--updates must be a full path.");
        UpdaterCommandLine.Parse(["--product", "worker"]).Error.Should().Be("--updates must be a full path.");
        UpdaterCommandLine.Parse(["--product"]).Error.Should().Be("Unknown or incomplete argument --product.");
        UpdaterCommandLine.Parse(["--url", "https://example.com"]).Error.Should().Be("Unknown or incomplete argument --url.");
    }

    [Fact]
    public void A_secured_work_folder_is_open_to_system_and_administrators_only()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Folder ACLs are Windows only.");
        if (!OperatingSystem.IsWindows()) return;

        var folder = Path.Combine(_root, "secured");
        try
        {
            SecureFolder.Create(folder, secure: true);

            DescribeAccess(folder).Should().BeEquivalentTo(["S-1-5-18 FullControl", "S-1-5-32-544 FullControl"]);
            new DirectoryInfo(folder).GetAccessControl().AreAccessRulesProtected.Should().BeTrue();
        }
        finally
        {
            OpenToEveryoneAgain(folder);
        }
    }

    [SupportedOSPlatform("windows")]
    private static void OpenToEveryoneAgain(string folder)
    {
        if (!Directory.Exists(folder)) return;
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: false, preserveInheritance: false);
        new DirectoryInfo(folder).SetAccessControl(security);
    }

    [SupportedOSPlatform("windows")]
    private static List<string> DescribeAccess(string folder) =>
        new DirectoryInfo(folder).GetAccessControl()
            .GetAccessRules(includeExplicit: true, includeInherited: true, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Select(rule => $"{rule.IdentityReference.Value} {rule.FileSystemRights}")
            .ToList();
}
