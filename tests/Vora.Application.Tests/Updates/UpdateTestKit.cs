using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Updates;
using Vora.Transcoding.Updates;

namespace Vora.Application.Tests.Updates;

internal sealed class UpdateTestKit : IDisposable
{
    public const string Running = "1.5.0";

    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public UpdateTestKit(bool bundledDatabase = true)
    {
        Folder = Path.Combine(Path.GetTempPath(), "vora-update-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        Install = new ServerInstall(true, bundledDatabase, Folder, ServerInstall.DefaultLatestRelease, ServerInstall.DefaultSource, _key.ExportSubjectPublicKeyInfoPem());
        var factory = Substitute.For<IHttpClientFactory>();
        factory.CreateClient(Arg.Any<string>()).Returns(_ => new HttpClient(GitHub, disposeHandler: false));
        HttpFactory = factory;
        Checker = new ServerUpdateChecker(HttpFactory, Install, new RunningServerVersion(Running), State, Clock, NullLogger<ServerUpdateChecker>.Instance);
    }

    public string Folder { get; }

    public ServerInstall Install { get; }

    public FakeGitHub GitHub { get; } = new();

    public IHttpClientFactory HttpFactory { get; }

    public ServerUpdateState State { get; } = new();

    public ManualClock Clock { get; } = new(new DateTimeOffset(2026, 12, 16, 20, 0, 0, TimeSpan.Zero));

    public ServerUpdateChecker Checker { get; }

    public byte[] Installer(string version) => Encoding.UTF8.GetBytes($"the Vora {version} installer");

    public void Release(string version, bool withInstaller = true, ECDsa? signedBy = null, string product = UpdateProducts.Server)
    {
        GitHub.Latest = $$"""{ "tag_name": "v{{version}}", "html_url": "https://github.com/axufuris/VoraMediaServer/releases/tag/v{{version}}", "draft": false, "prerelease": false }""";
        if (!withInstaller) return;
        var installer = Installer(version);
        var manifest = new UpdateManifest(
            product, version, UpdateProducts.InstallerName(product, version), installer.Length,
            Convert.ToHexString(SHA256.HashData(installer)), "What changed", null).ToJson();
        var folder = $"/axufuris/VoraMediaServer/releases/download/v{version}/";
        GitHub.Files[folder + "update-manifest-server.json"] = manifest;
        GitHub.Files[folder + "update-manifest-server.json.sig"] = (signedBy ?? _key).SignData(manifest, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        GitHub.Files[folder + UpdateProducts.InstallerName(UpdateProducts.Server, version)] = installer;
    }

    public string File(string name) => Path.Combine(Folder, name);

    public void Dispose()
    {
        _key.Dispose();
        Directory.Delete(Folder, recursive: true);
    }
}

internal sealed class FakeGitHub : HttpMessageHandler
{
    public const string ETag = "\"latest-1\"";

    public string? Latest { get; set; }

    public Dictionary<string, byte[]> Files { get; } = [];

    public List<string> Requested { get; } = [];

    public List<string?> IfNoneMatch { get; } = [];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var uri = request.RequestUri ?? throw new InvalidOperationException("No address");
        lock (Requested) Requested.Add(uri.AbsoluteUri);
        if (uri.Host == "api.github.com")
        {
            IfNoneMatch.Add(request.Headers.TryGetValues("If-None-Match", out var values) ? string.Join(',', values) : null);
            if (Latest is null) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            if (request.Headers.TryGetValues("If-None-Match", out var sent) && sent.Contains(ETag))
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotModified));
            }
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Latest, Encoding.UTF8, "application/json") };
            answer.Headers.ETag = new System.Net.Http.Headers.EntityTagHeaderValue(ETag);
            return Task.FromResult(answer);
        }
        return Task.FromResult(Files.TryGetValue(uri.AbsolutePath, out var bytes)
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) }
            : new HttpResponseMessage(HttpStatusCode.NotFound));
    }
}

internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public void Advance(TimeSpan by) => _now += by;

    public void Set(DateTimeOffset at) => _now = at;

    public override DateTimeOffset GetUtcNow() => _now;
}

internal sealed class FakeUpdateHost : IServerUpdateHost
{
    public long Free { get; set; } = 100L * 1024 * 1024 * 1024;

    public string? SnapshotRefusal { get; set; }

    public List<string> Snapshots { get; } = [];

    public int ServiceStarts { get; private set; }

    public string UpdateLogFolder => @"C:\Windows\SystemTemp\VoraUpdate";

    public ManualResetEventSlim? HoldFreeSpaceCheck { get; set; }

    public long FreeBytes(string folder)
    {
        HoldFreeSpaceCheck?.Wait(TimeSpan.FromSeconds(30));
        return Free;
    }

    public Task<string?> SnapshotDatabaseAsync(string destination, CancellationToken cancellationToken)
    {
        Snapshots.Add(destination);
        if (SnapshotRefusal is null) System.IO.File.WriteAllText(destination, "dump");
        return Task.FromResult(SnapshotRefusal);
    }

    public void StartUpdateService() => ServiceStarts++;
}
