using NSubstitute;
using Vora.Application.Books;
using Vora.Application.Books.Activity;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Logging;
using Vora.Application.Media;
using Vora.Application.Tests.Logging;

namespace Vora.Application.Tests.Books.Activity;

public sealed class ReaderErrorManagerTests : IDisposable
{
    private readonly LogTap _log = new();
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly IReaderErrorLimiter _limiter = Substitute.For<IReaderErrorLimiter>();
    private readonly Guid _profile = Guid.NewGuid();
    private readonly Guid _book = Guid.NewGuid();
    private readonly Guid _library = Guid.NewGuid();

    public ReaderErrorManagerTests()
    {
        _limiter.Allows(default, default!).ReturnsForAnyArgs(true);
        _books.GetItemsAsync(default!, default, default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs([]);
        _comics.GetIssueItemsAsync(default!, default, default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs([]);
    }

    public void Dispose() => _log.Dispose();

    private Task<bool> ReportAsync(ReaderErrorDto error) =>
        new ReaderErrorManager(_books, _comics, _limiter, _log.Factory).ReportAsync(_profile, new ReadingDevice("d1", "Vora for Roku", "Living room"), error, MediaAccessFilter.Everything, TestContext.Current.CancellationToken);

    [Fact]
    public async Task A_report_is_one_warning_that_names_the_app_the_device_the_place_and_the_book()
    {
        _books.GetItemsAsync(default!, default, default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs([new BookListItemVM { Id = _book, LibraryId = _library, Title = "Salt" }]);

        (await ReportAsync(new ReaderErrorDto
        {
            Kind = "chapter", Version = "1.7.0", ItemId = _book, Message = "Could not draw\r\nFAKE LINE",
            Position = """{"href":"two.xhtml","text":{"highlight":"secret words"},"locations":{"progression":0.42}}"""
        })).Should().BeTrue();

        var line = _log.Lines.Should().ContainSingle().Subject;
        line.Level.Should().Be(VoraLogLevel.Warning);
        line.Category.Should().Be("Vora.Clients.Reading");
        line.Message.Should().Be("A chapter failed in Vora for Roku 1.7.0 on Living room at two.xhtml, 42% of the chapter: Could not draw  FAKE LINE");
        line.Scope.Should().Be(new LogSubject { LibraryId = _library, Item = "Salt", ItemId = _book, Job = "Reading" });
    }

    [Fact]
    public async Task A_title_the_profile_may_not_open_is_not_named_and_odd_values_are_cut()
    {
        await ReportAsync(new ReaderErrorDto { Kind = "surprise", ItemId = _book, Message = new string('x', 5000), Position = "{\"text\": broken" });

        var line = _log.Lines.Should().ContainSingle().Subject;
        line.Message.Should().StartWith("Something failed in Vora for Roku on Living room at an unknown place: xxx").And.NotContain("broken");
        line.Message.Length.Should().BeLessThan(600);
        line.Scope.Should().Be(new LogSubject { Job = "Reading" });
    }

    [Fact]
    public async Task Too_many_reports_write_nothing()
    {
        _limiter.Allows(_profile, "d1").Returns(false);

        (await ReportAsync(new ReaderErrorDto { Kind = "page" })).Should().BeFalse();
        _log.Lines.Should().BeEmpty();
    }
}
