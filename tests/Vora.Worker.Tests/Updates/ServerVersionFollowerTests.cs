using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Vora.Transcoding.Updates;
using Vora.Worker.Tests.Connection;
using Vora.Worker.Updates;

namespace Vora.Worker.Tests.Updates;

public sealed class ServerVersionFollowerTests : IDisposable
{
    private const string ServerVersion = "1.6.0";
    private const string UpdateService = "VoraWorkerUpdate";
    private static readonly Uri Source = new("https://releases.example/download/");

    private readonly string _updates = Path.Combine(Path.GetTempPath(), "vora-follow-" + Guid.NewGuid().ToString("N"));
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly ReleaseHost _releases = new();
    private readonly StarterSpy _starter = new();
    private readonly Clock _clock = new(new DateTimeOffset(2026, 12, 16, 12, 0, 0, TimeSpan.Zero));
    private readonly ListLogger<ServerVersionFollower> _logs = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _key.Dispose();
        if (Directory.Exists(_updates)) Directory.Delete(_updates, recursive: true);
    }

    private ServerVersionFollower Follower(bool enabled = true) => new(
        new HttpClient(_releases),
        new FollowSettings(enabled, Source, _updates, UpdateService, _key.ExportSubjectPublicKeyInfoPem()),
        _starter,
        "1.5.0",
        _clock,
        _logs);

    private byte[] Publish(string version, string installerText = "the installer", Func<UpdateManifest, UpdateManifest>? change = null)
    {
        var installer = Encoding.UTF8.GetBytes(installerText);
        var manifest = new UpdateManifest(
            UpdateProducts.Worker,
            version,
            UpdateProducts.InstallerName(UpdateProducts.Worker, version),
            installer.Length,
            Convert.ToHexString(SHA256.HashData(installer)),
            null,
            null);
        manifest = change?.Invoke(manifest) ?? manifest;
        var json = manifest.ToJson();
        _releases.Files[$"v{version}/{UpdateProducts.ManifestName(UpdateProducts.Worker)}"] = json;
        _releases.Files[$"v{version}/{UpdateProducts.SignatureName(UpdateProducts.Worker)}"] = _key.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        _releases.Files[$"v{version}/{UpdateProducts.InstallerName(UpdateProducts.Worker, version)}"] = installer;
        return installer;
    }

    private string Updates(string name) => Path.Combine(_updates, name);

    [Fact]
    public async Task A_signed_release_of_the_servers_version_is_downloaded_and_handed_to_the_update_service()
    {
        var installer = Publish(ServerVersion);

        var outcome = await Follower().FollowAsync(ServerVersion, Ct);

        outcome.Should().Be(FollowOutcome.Started);
        _starter.Started.Should().Equal(UpdateService);
        File.ReadAllBytes(Updates("Vora-Worker-Setup-1.6.0.exe")).Should().Equal(installer);
        File.ReadAllBytes(Updates("update-manifest-worker.json")).Should().Equal(_releases.Files["v1.6.0/update-manifest-worker.json"]);
        File.ReadAllBytes(Updates("update-manifest-worker.json.sig")).Should().Equal(_releases.Files["v1.6.0/update-manifest-worker.json.sig"]);
        UpdateRequest.Parse(File.ReadAllBytes(Updates(UpdateRequest.FileName))).Should().Be(new UpdateRequest(UpdateProducts.Worker, ServerVersion));
        _releases.Requested.Should().Equal(
            "/download/v1.6.0/update-manifest-worker.json",
            "/download/v1.6.0/update-manifest-worker.json.sig",
            "/download/v1.6.0/Vora-Worker-Setup-1.6.0.exe");
        Directory.GetFiles(_updates, "*.part").Should().BeEmpty();
    }

    [Fact]
    public async Task An_older_server_version_is_followed_too()
    {
        Publish("1.4.2");

        (await Follower().FollowAsync("1.4.2", Ct)).Should().Be(FollowOutcome.Started);
    }

    [Fact]
    public async Task Switched_off_it_downloads_nothing()
    {
        Publish(ServerVersion);

        (await Follower(enabled: false).FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Off);

        _releases.Requested.Should().BeEmpty();
        _starter.Started.Should().BeEmpty();
    }

    [Theory]
    [InlineData("1.6.0-dev")]
    [InlineData("unknown")]
    [InlineData("1.6")]
    [InlineData("../1.6.0")]
    public async Task A_server_version_that_is_not_a_release_is_not_followed(string version)
    {
        (await Follower().FollowAsync(version, Ct)).Should().Be(FollowOutcome.NotARelease);

        _releases.Requested.Should().BeEmpty();
    }

    [Fact]
    public async Task A_release_without_a_windows_worker_starts_nothing()
    {
        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Unavailable);

        _starter.Started.Should().BeEmpty();
        File.Exists(Updates(UpdateRequest.FileName)).Should().BeFalse();
        _logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Error && entry.Message.Contains("answered 404", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_manifest_signed_by_another_key_is_refused_before_the_installer_is_fetched()
    {
        Publish(ServerVersion);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        _releases.Files["v1.6.0/update-manifest-worker.json.sig"] =
            other.SignData(_releases.Files["v1.6.0/update-manifest-worker.json"], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Refused);

        _releases.Requested.Should().NotContain(path => path.EndsWith(".exe", StringComparison.Ordinal));
        _starter.Started.Should().BeEmpty();
        File.Exists(Updates(UpdateRequest.FileName)).Should().BeFalse();
    }

    [Fact]
    public async Task A_manifest_for_another_version_than_the_servers_is_refused()
    {
        Publish(ServerVersion, change: manifest => manifest with { Version = "1.6.1", File = "Vora-Worker-Setup-1.6.1.exe" });

        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Refused);

        _starter.Started.Should().BeEmpty();
    }

    [Fact]
    public async Task An_installer_that_does_not_match_the_manifest_is_deleted_and_nothing_starts()
    {
        Publish(ServerVersion);
        _releases.Files["v1.6.0/Vora-Worker-Setup-1.6.0.exe"] = Encoding.UTF8.GetBytes("the installeR");

        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Refused);

        Directory.GetFiles(_updates).Should().BeEmpty();
        _starter.Started.Should().BeEmpty();
    }

    [Fact]
    public async Task An_installer_longer_than_the_manifest_says_is_cut_off_and_refused()
    {
        Publish(ServerVersion);
        _releases.Files["v1.6.0/Vora-Worker-Setup-1.6.0.exe"] = Encoding.UTF8.GetBytes("the installer and then some more");

        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Refused);

        Directory.GetFiles(_updates).Should().BeEmpty();
    }

    [Fact]
    public async Task An_installer_already_downloaded_and_matching_is_not_fetched_again()
    {
        var installer = Publish(ServerVersion);
        Directory.CreateDirectory(_updates);
        File.WriteAllBytes(Updates("Vora-Worker-Setup-1.6.0.exe"), installer);

        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Started);

        _releases.Requested.Should().NotContain(path => path.EndsWith(".exe", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_same_version_is_tried_again_only_after_half_an_hour()
    {
        Publish(ServerVersion);
        await Follower().FollowAsync(ServerVersion, Ct);
        _releases.Requested.Clear();

        _clock.Advance(TimeSpan.FromMinutes(29));
        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.TriedRecently);
        _releases.Requested.Should().BeEmpty();

        _clock.Advance(TimeSpan.FromMinutes(2));
        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Started);
        _starter.Started.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_different_version_is_tried_at_once()
    {
        Publish(ServerVersion);
        Publish("1.6.1");
        await Follower().FollowAsync(ServerVersion, Ct);

        (await Follower().FollowAsync("1.6.1", Ct)).Should().Be(FollowOutcome.Started);
    }

    [Fact]
    public async Task An_update_service_that_will_not_start_is_logged_not_thrown()
    {
        Publish(ServerVersion);
        _starter.Failure = new InvalidOperationException("Cannot start service VoraWorkerUpdate.");

        (await Follower().FollowAsync(ServerVersion, Ct)).Should().Be(FollowOutcome.Unavailable);

        _logs.Entries.Should().Contain(entry => entry.Level == LogLevel.Error && entry.Message.Contains("Cannot start service", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(null, true, "https://github.com/axufuris/VoraMediaServer/releases/download/")]
    [InlineData("false", false, "https://github.com/axufuris/VoraMediaServer/releases/download/")]
    [InlineData("FALSE", false, "https://github.com/axufuris/VoraMediaServer/releases/download/")]
    [InlineData("true", true, "https://github.com/axufuris/VoraMediaServer/releases/download/")]
    public void Following_is_on_unless_set_to_false(string? follow, bool enabled, string source)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [FollowSettings.FollowKey] = follow }).Build();

        var settings = FollowSettings.Read(configuration, _updates, UpdateService);

        settings.Enabled.Should().Be(enabled);
        settings.Source.Should().Be(new Uri(source));
        settings.PublicKey.Should().Be(UpdateSignature.VoraPublicKey);
    }

    [Theory]
    [InlineData("http://192.168.1.5:8000/mirror", "http://192.168.1.5:8000/mirror/")]
    [InlineData("https://mirror.example/vora/", "https://mirror.example/vora/")]
    [InlineData("ftp://mirror.example/", "https://github.com/axufuris/VoraMediaServer/releases/download/")]
    [InlineData("not an address", "https://github.com/axufuris/VoraMediaServer/releases/download/")]
    public void The_download_source_can_be_moved(string configured, string expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [FollowSettings.SourceKey] = configured }).Build();

        FollowSettings.Read(configuration, _updates, UpdateService).Source.Should().Be(new Uri(expected));
    }

    private sealed class ReleaseHost : HttpMessageHandler
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public List<string> Requested { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            lock (Requested) Requested.Add(path);
            var key = path.StartsWith("/download/", StringComparison.Ordinal) ? path["/download/".Length..] : path;
            return Task.FromResult(Files.TryGetValue(key, out var bytes)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private sealed class Clock(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Advance(TimeSpan by) => _now += by;

        public override DateTimeOffset GetUtcNow() => _now;
    }

    private sealed class StarterSpy : IUpdateServiceStarter
    {
        public List<string> Started { get; } = [];

        public Exception? Failure { get; set; }

        public void Start(string serviceName)
        {
            if (Failure is not null) throw Failure;
            Started.Add(serviceName);
        }
    }
}
