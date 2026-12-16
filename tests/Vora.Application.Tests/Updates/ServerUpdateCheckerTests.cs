using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Updates;
using Vora.Transcoding.Updates;

namespace Vora.Application.Tests.Updates;

public sealed class ServerUpdateCheckerTests : IDisposable
{
    private readonly UpdateTestKit _kit = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _kit.Dispose();

    [Fact]
    public async Task A_newer_release_with_a_signed_server_installer_is_offered()
    {
        _kit.Release("1.6.0");

        var check = await _kit.Checker.CheckAsync(Ct);

        check.Problem.Should().BeNull();
        check.Found.Should().NotBeNull();
        check.Found?.Version.Should().Be("1.6.0");
        check.Found?.ReleasePage.Should().Be("https://github.com/axufuris/VoraMediaServer/releases/tag/v1.6.0");
        check.Found?.Manifest.File.Should().Be("Vora-Server-Setup-1.6.0.exe");
        _kit.State.LastCheck.Should().Be(check);
        _kit.GitHub.Requested.Should().NotContain(address => address.EndsWith(".exe", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("1.5.0")]
    [InlineData("1.4.9")]
    public async Task The_same_or_an_older_release_offers_nothing(string version)
    {
        _kit.Release(version);

        var check = await _kit.Checker.CheckAsync(Ct);

        check.Found.Should().BeNull();
        check.Problem.Should().BeNull();
    }

    [Fact]
    public async Task A_release_whose_windows_installer_is_not_out_yet_says_so()
    {
        _kit.Release("1.6.0", withInstaller: false);

        var check = await _kit.Checker.CheckAsync(Ct);

        check.Found.Should().BeNull();
        check.Problem.Should().Be("Vora 1.6.0 is out, but its Windows installer is not published yet.");
    }

    [Fact]
    public async Task A_manifest_signed_by_another_key_is_refused()
    {
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _kit.Release("1.6.0", signedBy: other);

        var check = await _kit.Checker.CheckAsync(Ct);

        check.Found.Should().BeNull();
        check.Problem.Should().StartWith("Vora 1.6.0 was found but refused: The manifest's signature");
    }

    [Fact]
    public async Task A_worker_manifest_is_not_taken_for_the_server()
    {
        _kit.Release("1.6.0", product: UpdateProducts.Worker);

        var check = await _kit.Checker.CheckAsync(Ct);

        check.Found.Should().BeNull();
        check.Problem.Should().Contain("not the server");
    }

    [Fact]
    public async Task An_unchanged_release_is_asked_with_its_etag_and_keeps_the_last_answer()
    {
        _kit.Release("1.6.0");
        var first = await _kit.Checker.CheckAsync(Ct);
        _kit.Clock.Advance(TimeSpan.FromHours(8));

        var second = await _kit.Checker.CheckAsync(Ct);

        _kit.GitHub.IfNoneMatch.Should().Equal(null, FakeGitHub.ETag);
        second.Found.Should().Be(first.Found);
        second.At.Should().Be(first.At + TimeSpan.FromHours(8));
    }

    [Fact]
    public async Task A_build_that_is_not_a_release_is_never_updated()
    {
        _kit.Release("1.6.0");
        var checker = new ServerUpdateChecker(
            _kit.HttpFactory, _kit.Install, new RunningServerVersion("1.6.0-dev"), _kit.State, _kit.Clock, NullLogger<ServerUpdateChecker>.Instance);

        var check = await checker.CheckAsync(Ct);

        check.Found.Should().BeNull();
        check.Problem.Should().Contain("not a release");
        _kit.GitHub.Requested.Should().BeEmpty();
    }

    [Fact]
    public async Task GitHub_failing_keeps_what_was_found_before()
    {
        _kit.Release("1.6.0");
        var first = await _kit.Checker.CheckAsync(Ct);
        _kit.GitHub.Latest = null;
        _kit.State.Record(first with { ETag = null });

        var second = await _kit.Checker.CheckAsync(Ct);

        second.Found.Should().BeNull();
        second.Problem.Should().Be("GitHub answered 404 when Vora checked for an update.");
    }

    [Theory]
    [InlineData("WindowsInstaller", true, true)]
    [InlineData("WindowsInstaller", false, false)]
    [InlineData("Docker", true, false)]
    [InlineData(null, true, false)]
    public void Only_a_windows_install_made_by_the_installer_updates_itself(string? kind, bool windows, bool expected)
    {
        var folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "vora-updates"));
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Vora:Install:Kind"] = kind,
            ["Vora:Install:UpdatesFolder"] = folder,
            ["Vora:Install:Database"] = "Bundled"
        }).Build();

        var install = ServerInstall.Read(configuration, windows);

        install.CanUpdate.Should().Be(expected);
        install.BundledDatabase.Should().BeTrue();
        install.UpdatesFolder.Should().Be(folder);
    }

    [Theory]
    [InlineData(null, "axufuris/VoraMediaServer")]
    [InlineData("someone/vora-fork", "someone/vora-fork")]
    [InlineData("https://evil.example/x", "axufuris/VoraMediaServer")]
    [InlineData("../../x", "axufuris/VoraMediaServer")]
    public void The_repository_can_be_moved_only_to_another_github_repository(string? configured, string expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            [ServerInstall.RepositoryKey] = configured
        }).Build();

        ServerInstall.Read(configuration, windows: true).Repository.Should().Be(expected);
    }
}
