using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Vora.Application.Books.ReadAlong;

public static class BookFingerprint
{
    private const int SampleSize = 256 * 1024;
    private const int Samples = 16;

    public static string Of(string path)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Add(hash, path);
        return Finish(hash);
    }

    public static string Of(IEnumerable<BookFile> audio)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var file in audio) Add(hash, file.Path);
        return Finish(hash);
    }

    private static void Add(IncrementalHash hash, string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> length = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64LittleEndian(length, file.Length);
        hash.AppendData(length);

        var buffer = new byte[SampleSize];
        if (file.Length <= (long)SampleSize * Samples)
        {
            for (int read; (read = file.Read(buffer)) > 0;) hash.AppendData(buffer, 0, read);
            return;
        }
        for (var sample = 0; sample < Samples; sample++)
        {
            file.Position = (file.Length - SampleSize) * sample / (Samples - 1);
            hash.AppendData(buffer, 0, file.ReadAtLeast(buffer, SampleSize, throwOnEndOfStream: false));
        }
    }

    private static string Finish(IncrementalHash hash) => Convert.ToHexStringLower(hash.GetHashAndReset())[..32];
}
