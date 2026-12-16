using System.Security.Cryptography;

namespace Vora.Transcoding.Updates;

public static class UpdateSignature
{
    public const string VoraPublicKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEPAlCmtUA9xZlrXGQHLjdAvdQtAbW
        mBKJZklY8D7cJyA6fo+ik2YvNXK5ulT4Pbj9j+BH9Q/MCDMRY5G423KseQ==
        -----END PUBLIC KEY-----
        """;

    private const int KeySize = 256;

    public static bool IsValid(ReadOnlySpan<byte> manifest, ReadOnlySpan<byte> signature, string publicKeyPem)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKeyPem);
            return key.KeySize == KeySize
                && key.VerifyData(manifest, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            return false;
        }
    }
}
