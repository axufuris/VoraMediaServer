using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Plugins.Providers.Local;

namespace Vora.Application.Tests.Metadata;

public sealed class LocalMediaFoldersTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "vora-nfo-share-" + Guid.NewGuid().ToString("N"));

    public LocalMediaFoldersTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); }
        catch (IOException) { }
    }

    [Fact]
    public void An_nfo_another_program_has_open_for_writing_is_still_read()
    {
        var path = Path.Combine(_directory, "movie.nfo");
        File.WriteAllText(path, "<movie><title>Heat</title></movie>");
        using var writer = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.Read);

        var roots = new LocalMediaFolders(NullLogger.Instance).Document(path);

        roots.Should().ContainSingle();
        ((string?)roots[0].Element("title")).Should().Be("Heat");
    }
}
