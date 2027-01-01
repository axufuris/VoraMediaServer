using System.IO.Compression;
using System.Text;

namespace Vora.Application.Tests.Books.Files;

internal static class TestZip
{
    public static byte[] Of(params (string Name, string Content)[] files) =>
        Of(files.Select(file => (file.Name, Encoding.UTF8.GetBytes(file.Content))).ToArray());

    public static byte[] Of(params (string Name, byte[] Content)[] files)
    {
        using var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(content);
            }
        }
        return output.ToArray();
    }
}
