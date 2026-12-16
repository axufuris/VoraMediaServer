using System.Security.Cryptography;
using System.Text;
using Vora.Transcoding.Updates;

namespace Vora.Updater.Tests;

public sealed class UpdateVerifierTests : IDisposable
{
    private const string OpenSslPublicKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEDrkqeK9o5StYrFJzJ2LDT63Jt66M
        WNSpzrdxtnTcQyDVU4y63uc0IinahffEvYDhaFdvJ3EXJfGIoHIP3csLAw==
        -----END PUBLIC KEY-----
        """;

    private const string OpenSslManifest =
        """{"product":"worker","version":"1.5.0","file":"Vora-Worker-Setup-1.5.0.exe","size":5,"sha256":"2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824","notes":"https://github.com/axufuris/VoraMediaServer/releases/tag/v1.5.0","minFrom":null}""";

    private const string OpenSslSignature = "MEYCIQC40NJ9GQ0xnxZAFN4odNoKP6NDEX5IGigVWzSsIB/7pwIhAN1tbjqCACKpjyBBG1hh0e3fOySAolRfdpcBXd4fUhkb";

    private static readonly UpdateTarget Server = new(UpdateProducts.Server, "1.4.0");

    private readonly TestSigner _signer = new();

    public void Dispose() => _signer.Dispose();

    private UpdateVerdict Check(UpdateManifest manifest, UpdateTarget target)
    {
        var json = manifest.ToJson();
        return UpdateVerifier.Check(json, _signer.Sign(json), target, _signer.PublicKey);
    }

    private static UpdateManifest Manifest(string version, string product = UpdateProducts.Server, string? minFrom = null) =>
        TestSigner.ManifestFor(product, version, TestSigner.InstallerBytes(), minFrom);

    [Fact]
    public void A_manifest_signed_by_openssl_dgst_is_accepted()
    {
        var verdict = UpdateVerifier.Check(
            Encoding.UTF8.GetBytes(OpenSslManifest),
            Convert.FromBase64String(OpenSslSignature),
            new UpdateTarget(UpdateProducts.Worker, "1.4.0", RequiredVersion: "1.5.0"),
            OpenSslPublicKey);

        verdict.Refusal.Should().BeNull();
        verdict.Manifest.Should().Be(new UpdateManifest(
            "worker",
            "1.5.0",
            "Vora-Worker-Setup-1.5.0.exe",
            5,
            "2cf24dba5fb0a30e26e83b2ac5b9e29e1b161e5c1fa7425e73043362938b9824",
            "https://github.com/axufuris/VoraMediaServer/releases/tag/v1.5.0",
            null));
    }

    [Fact]
    public void Voras_own_key_is_a_p256_public_key_and_refuses_what_another_key_signed()
    {
        using var key = ECDsa.Create();
        key.ImportFromPem(UpdateSignature.VoraPublicKey);
        key.KeySize.Should().Be(256);
        key.ExportParameters(false).Curve.Oid.FriendlyName.Should().BeOneOf("nistP256", "ECDSA_P256");

        var json = Encoding.UTF8.GetBytes(OpenSslManifest);
        UpdateVerifier.Check(json, Convert.FromBase64String(OpenSslSignature), new UpdateTarget(UpdateProducts.Worker, "1.4.0", "1.5.0"), UpdateSignature.VoraPublicKey)
            .Refusal.Should().Be("The manifest's signature does not match Vora's update key.");
    }

    [Fact]
    public void A_changed_byte_a_wrong_key_or_a_garbled_signature_is_refused()
    {
        var json = Manifest("1.5.0").ToJson();
        var signature = _signer.Sign(json);
        var changed = json.ToArray();
        changed[^3] ^= 1;
        using var other = new TestSigner();

        UpdateVerifier.Check(changed, signature, Server, _signer.PublicKey).Refusal.Should().Contain("signature");
        UpdateVerifier.Check(json, signature, Server, other.PublicKey).Refusal.Should().Contain("signature");
        UpdateVerifier.Check(json, [1, 2, 3], Server, _signer.PublicKey).Refusal.Should().Contain("signature");
        UpdateVerifier.Check(json, signature, Server, "not a key").Refusal.Should().Contain("signature");
    }

    [Fact]
    public void A_p384_key_is_not_taken_for_vora_s_key()
    {
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        var json = Manifest("1.5.0").ToJson();
        var signature = p384.SignData(json, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        UpdateSignature.IsValid(json, signature, p384.ExportSubjectPublicKeyInfoPem()).Should().BeFalse();
    }

    [Fact]
    public void A_signed_file_that_is_no_manifest_is_refused()
    {
        var json = Encoding.UTF8.GetBytes("""{"product":"server","version":"1.5.0"}""");

        UpdateVerifier.Check(json, _signer.Sign(json), Server, _signer.PublicKey).Refusal
            .Should().Be("The signed manifest is not a complete update manifest.");
    }

    [Fact]
    public void The_server_takes_only_a_newer_server_release_named_as_its_installer()
    {
        Check(Manifest("1.5.0"), Server).Manifest.Should().NotBeNull();
        Check(Manifest("1.10.0"), Server with { RunningVersion = "1.9.3" }).Manifest.Should().NotBeNull();

        Check(Manifest("1.4.0"), Server).Refusal.Should().Be("Version 1.4.0 is not newer than the installed 1.4.0.");
        Check(Manifest("1.3.9"), Server).Refusal.Should().Be("Version 1.3.9 is not newer than the installed 1.4.0.");
        Check(Manifest("1.5.0", UpdateProducts.Worker), Server).Refusal.Should().Be("The manifest is for the worker, not the server.");
        Check(Manifest("1.5.0-beta.1"), Server).Refusal.Should().Be("The manifest's version 1.5.0-beta.1 is not a release version.");
        Check(Manifest("1.5.0") with { File = "Vora-Worker-Setup-1.5.0.exe" }, Server).Refusal
            .Should().Be("The manifest names Vora-Worker-Setup-1.5.0.exe, not Vora-Server-Setup-1.5.0.exe.");
        Check(Manifest("1.5.0") with { File = @"..\Vora-Server-Setup-1.5.0.exe" }, Server).Refusal.Should().StartWith("The manifest names");
        Check(Manifest("1.5.0"), Server with { RunningVersion = "1.4.0-dev" }).Refusal
            .Should().Be("This install is version 1.4.0-dev, not a release, so it is not updated.");
    }

    [Fact]
    public void Min_from_holds_back_an_install_that_is_too_old()
    {
        Check(Manifest("1.7.0", minFrom: "1.6.0"), Server).Refusal
            .Should().Be("Version 1.7.0 installs only over 1.6.0 or later; install 1.6.0 first.");
        Check(Manifest("1.7.0", minFrom: "1.4.0"), Server).Manifest.Should().NotBeNull();
        Check(Manifest("1.7.0", minFrom: "soon"), Server).Refusal.Should().Be("The manifest's minFrom soon is not a release version.");
    }

    [Fact]
    public void A_worker_takes_exactly_the_version_asked_for_even_an_older_one()
    {
        var worker = new UpdateTarget(UpdateProducts.Worker, "1.5.0", RequiredVersion: "1.4.0");

        Check(Manifest("1.4.0", UpdateProducts.Worker), worker).Manifest.Should().NotBeNull();
        Check(Manifest("1.5.1", UpdateProducts.Worker), worker).Refusal.Should().Be("The manifest is version 1.5.1, not 1.4.0 as asked.");
        Check(Manifest("1.4.0"), worker).Refusal.Should().Be("The manifest is for the server, not the worker.");
    }

    [Theory]
    [InlineData("1.4.0", true)]
    [InlineData("0.0.1", true)]
    [InlineData("10.20.30", true)]
    [InlineData("1.4", false)]
    [InlineData("1.4.0.1", false)]
    [InlineData("v1.4.0", false)]
    [InlineData("1.4.0-rc.1", false)]
    [InlineData(" 1.4.0 ", true)]
    [InlineData("1.+4.0", false)]
    [InlineData("1.٤.0", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_plain_three_part_versions_are_release_versions(string? text, bool release)
    {
        (ReleaseVersion.Parse(text) is not null).Should().Be(release);
    }

    [Fact]
    public async Task The_installer_must_have_the_manifests_size_and_sha256()
    {
        var installer = TestSigner.InstallerBytes();
        var manifest = TestSigner.ManifestFor(UpdateProducts.Server, "1.5.0", installer);
        var path = Path.Combine(Path.GetTempPath(), "vora-update-" + Guid.NewGuid().ToString("N") + ".exe");
        try
        {
            await File.WriteAllBytesAsync(path, installer, TestContext.Current.CancellationToken);
            (await UpdateVerifier.WhyFileRefusedAsync(path, manifest, TestContext.Current.CancellationToken)).Should().BeNull();
            (await UpdateVerifier.WhyFileRefusedAsync(path, manifest with { Sha256 = manifest.Sha256.ToLowerInvariant() }, TestContext.Current.CancellationToken)).Should().BeNull();

            installer[0] ^= 1;
            await File.WriteAllBytesAsync(path, installer, TestContext.Current.CancellationToken);
            (await UpdateVerifier.WhyFileRefusedAsync(path, manifest, TestContext.Current.CancellationToken))
                .Should().Be($"The SHA-256 of {Path.GetFileName(path)} does not match the manifest.");

            await File.WriteAllBytesAsync(path, [.. installer, 0], TestContext.Current.CancellationToken);
            (await UpdateVerifier.WhyFileRefusedAsync(path, manifest, TestContext.Current.CancellationToken))
                .Should().Be($"{Path.GetFileName(path)} is {installer.Length + 1} bytes, not the {installer.Length} the manifest gives.");
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void A_request_names_a_known_product_and_a_release_version()
    {
        UpdateRequest.Parse(new UpdateRequest("worker", "1.5.0").ToJson()).Should().Be(new UpdateRequest("worker", "1.5.0"));
        UpdateRequest.Parse(Encoding.UTF8.GetBytes("""{"product":"tools","version":"1.5.0"}""")).Should().BeNull();
        UpdateRequest.Parse(Encoding.UTF8.GetBytes("""{"product":"worker","version":"..\\1.5.0"}""")).Should().BeNull();
        UpdateRequest.Parse(Encoding.UTF8.GetBytes("not json")).Should().BeNull();

        var request = new UpdateRequest("worker", "1.5.0");
        request.ManifestName.Should().Be("update-manifest-worker.json");
        request.SignatureName.Should().Be("update-manifest-worker.json.sig");
        request.InstallerName.Should().Be("Vora-Worker-Setup-1.5.0.exe");
        new UpdateRequest("server", "1.5.0").InstallerName.Should().Be("Vora-Server-Setup-1.5.0.exe");
    }
}
