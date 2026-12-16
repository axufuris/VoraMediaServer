using System.Security.Cryptography;
using System.Text;
using Vora.Transcoding.Updates;

namespace Vora.Updater.Tests;

internal sealed class TestSigner : IDisposable
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public string PublicKey => _key.ExportSubjectPublicKeyInfoPem();

    public byte[] Sign(byte[] data) => _key.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

    public void Dispose() => _key.Dispose();

    public static byte[] InstallerBytes(string text = "an installer") => Encoding.UTF8.GetBytes(text);

    public static UpdateManifest ManifestFor(string product, string version, byte[] installer, string? minFrom = null) => new(
        product,
        version,
        UpdateProducts.InstallerName(product, version),
        installer.Length,
        Convert.ToHexString(SHA256.HashData(installer)),
        $"https://github.com/axufuris/VoraMediaServer/releases/tag/v{version}",
        minFrom);
}
