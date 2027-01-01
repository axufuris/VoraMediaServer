using System.Text;
using Microsoft.Extensions.Logging;
using Vora.Application.Logging;
using Vora.Application.Logging.ViewModels;

namespace Vora.Application.Tests.Logging;

public sealed class LogSubjectTests : IDisposable
{
    private readonly LogTap _log = new();
    private readonly Guid _library = Guid.NewGuid();
    private readonly Guid _book = Guid.NewGuid();

    public void Dispose() => _log.Dispose();

    [Fact]
    public async Task A_line_carries_what_it_is_about_whichever_class_writes_it()
    {
        var scan = _log.Factory.CreateLogger("Vora.Scan");
        var tags = _log.Factory.CreateLogger("Vora.Tags");

        using (scan.BeginScope(new LogSubject { Library = "Shelf", LibraryId = _library, Job = ReadingJobs.Scan }))
        {
            using (scan.BeginScope("the web server's own scope"))
            using (scan.BeginScope(new LogSubject { Item = "Salt.epub", ItemId = _book }))
            {
                await Task.Run(() => tags.LogWarning("No tags"), TestContext.Current.CancellationToken);
            }
            scan.LogInformation("Done");
        }
        scan.LogInformation("Later");

        _log.Lines.Select(line => line.Scope).Should().Equal(
            new LogSubject { Library = "Shelf", LibraryId = _library, Item = "Salt.epub", ItemId = _book, Job = "Scan" },
            new LogSubject { Library = "Shelf", LibraryId = _library, Job = "Scan" },
            null);
    }

    [Fact]
    public void Another_item_inside_does_not_borrow_the_outer_one()
    {
        var outer = new LogSubject { Library = "Shelf", LibraryId = _library, Item = "Salt", ItemId = _book, Job = "Scan" };
        var other = Guid.NewGuid();

        LogSubject.Within(outer, new LogSubject { Item = "Stone" }).Should().Be(outer with { Item = "Stone", ItemId = null });
        LogSubject.Within(outer, new LogSubject { ItemId = other }).Should().Be(outer with { Item = null, ItemId = other });
        LogSubject.Within(outer, new LogSubject { ItemId = _book, Job = "Text" }).Should().Be(outer with { Job = "Text" });
        LogSubject.Within(outer, new LogSubject { LibraryId = other }).Should().Be(outer with { Library = null, LibraryId = other });
    }

    [Fact]
    public void The_log_can_be_narrowed_to_one_item_or_library_and_the_export_names_them()
    {
        var logger = _log.Factory.CreateLogger("Vora.Scan");
        using (logger.BeginScope(new LogSubject { Library = "Shelf\nforged", LibraryId = _library, Item = "Salt", ItemId = _book })) logger.LogWarning("Torn page");
        using (logger.BeginScope(new LogSubject { LibraryId = _library, Item = "Stone", ItemId = Guid.NewGuid() })) logger.LogWarning("Also here");
        logger.LogWarning("About nothing");

        Messages(new LogQueryRequest { ItemId = _book }).Should().Equal("Torn page");
        Messages(new LogQueryRequest { LibraryId = _library }).Should().Equal("Torn page", "Also here");
        Messages(new LogQueryRequest { Search = "stone" }).Should().Equal("Also here");

        using var export = _log.Manager.Export(new LogQueryRequest { ItemId = _book }, "txt", out _, out _);
        using var reader = new StreamReader(export, Encoding.UTF8);
        reader.ReadToEnd().TrimEnd().Should().EndWith($"Torn page {{library: Shelfforged, item: Salt, item id: {_book}}}").And.NotContain("\n");
    }

    private IEnumerable<string> Messages(LogQueryRequest request) => _log.Manager.Query(request).Entries.Select(entry => entry.Message);
}
