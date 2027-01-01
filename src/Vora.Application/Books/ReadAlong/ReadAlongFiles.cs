using System.IO.Compression;
using System.Text.Json;

namespace Vora.Application.Books.ReadAlong;

internal static class ReadAlongFiles
{
    private const int LargestFile = 64 * 1024 * 1024;

    public static T? Read<T>(string path) where T : class
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var content = new GZipStream(file, CompressionMode.Decompress);
            using var bounded = new MemoryStream();
            var buffer = new byte[81920];
            for (int read; (read = content.Read(buffer)) > 0;)
            {
                if (bounded.Length + read > LargestFile) return null;
                bounded.Write(buffer, 0, read);
            }
            return JsonSerializer.Deserialize<T>(bounded.GetBuffer().AsSpan(0, (int)bounded.Length));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
        {
            return null;
        }
    }

    public static void Write<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var unfinished = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var file = new FileStream(unfinished, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var content = new GZipStream(file, CompressionLevel.Optimal))
            {
                JsonSerializer.Serialize(content, value);
            }
            File.Move(unfinished, path, overwrite: true);
        }
        finally
        {
            File.Delete(unfinished);
        }
    }
}
