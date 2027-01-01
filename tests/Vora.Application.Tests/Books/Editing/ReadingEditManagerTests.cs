using NSubstitute;
using Vora.Application.Analysis;
using Vora.Application.Artwork;
using Vora.Application.Books.Editing;
using Vora.Application.Comics.Scanning;
using Vora.Application.Tasks;

namespace Vora.Application.Tests.Books.Editing;

public class ReadingEditManagerTests
{
    private readonly IReadingEditRepository _edits = Substitute.For<IReadingEditRepository>();
    private readonly IReadingNameRepository _names = Substitute.For<IReadingNameRepository>();
    private readonly IComicScanRepository _comics = Substitute.For<IComicScanRepository>();
    private readonly IArtworkThumbnailService _thumbnails = Substitute.For<IArtworkThumbnailService>();
    private readonly ITaskQueueManager _tasks = Substitute.For<ITaskQueueManager>();
    private readonly IClientNotifier _notifier = Substitute.For<IClientNotifier>();
    private readonly Guid _id = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private ReadingEditManager Manager => new(_edits, _names, _comics, _thumbnails, _tasks, _notifier);

    [Fact]
    public async Task Text_is_tidied_before_it_is_saved()
    {
        BookEdits? saved = null;
        _edits.SaveBookAsync(_id, Arg.Do<BookEdits>(e => saved = e), Arg.Any<CancellationToken>()).Returns(new SavedEdit(null, null));

        var found = await Manager.SaveBookAsync(_id, new BookEdits
        {
            Title = " First Light ",
            Subtitle = "  ",
            SeriesName = " The Lights ",
            Authors = [" Ada Example", "", "ada example", "Bo Second"],
            AgeRating = "teen 13+",
            LockedFields = ["title", "Cast", "LibraryId", "Match"]
        }, Token);

        found.Should().BeTrue();
        saved.Should().NotBeNull();
        (saved?.Title, saved?.Subtitle, saved?.SeriesName, saved?.AgeRating).Should().Be(("First Light", null, "The Lights", "Teen 13+"));
        saved?.Authors.Should().Equal("Ada Example", "Bo Second");
        saved?.LockedFields.Should().Equal("Title", "Cast");
        await _notifier.Received(1).NotifyMediaItemUpdatedAsync(_id);
    }

    [Fact]
    public async Task A_title_that_is_gone_changes_nothing()
    {
        (await Manager.SaveComicSeriesAsync(_id, new ComicSeriesEdits { Title = "Gone" }, Token)).Should().BeFalse();

        await _comics.DidNotReceiveWithAnyArgs().RefreshSeriesAsync(default, default);
        await _notifier.DidNotReceiveWithAnyArgs().NotifyMediaItemUpdatedAsync(default);
    }

    [Fact]
    public async Task An_edited_issue_refreshes_its_series_and_drops_the_old_covers_thumbnails()
    {
        var series = Guid.NewGuid();
        _edits.SaveComicIssueAsync(_id, Arg.Any<ComicIssueEdits>(), Arg.Any<CancellationToken>()).Returns(new SavedEdit(series, "/old.jpg"));

        await Manager.SaveComicIssueAsync(_id, new ComicIssueEdits { Title = "One", Credits = [new ComicCreditEdit { Role = "Writer", Names = [" Ada ", " "] }] }, Token);

        await _comics.Received(1).RefreshSeriesAsync(series, Arg.Any<CancellationToken>());
        _thumbnails.Received(1).RemoveThumbnailsForSource("/old.jpg");
        await _edits.Received(1).SaveComicIssueAsync(_id, Arg.Is<ComicIssueEdits>(e => e.Credits.Single().Names.Single() == "Ada"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Nothing_is_merged_with_itself_or_named_nothing()
    {
        (await Manager.MergeAsync(NamedKind.BookSeries, _id, _id, Token)).Should().Be(NameChange.NotAllowed);
        (await Manager.RenameAsync(NamedKind.Person, _id, "  ", Token)).Should().Be(NameChange.NotAllowed);
        (await Manager.AddNameAsync(_id, null, Token)).Should().Be(NameChange.NotAllowed);
        _names.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Merged_comic_series_are_put_in_order_again()
    {
        _names.MergeAsync(NamedKind.ComicSeries, _id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new NamesMerged(NameChange.Done, [_id]));

        (await Manager.MergeAsync(NamedKind.ComicSeries, _id, Guid.NewGuid(), Token)).Should().Be(NameChange.Done);

        await _comics.Received(1).RefreshSeriesAsync(_id, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Removing_a_name_scans_the_libraries_that_used_it()
    {
        var library = Guid.NewGuid();
        _names.ForgetAsync(NamedKind.Person, _id, Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new NameForgotten(true, [library]));

        (await Manager.ForgetNameAsync(NamedKind.Person, _id, Guid.NewGuid(), Token)).Should().BeTrue();

        _tasks.Received(1).QueueScanLibrary(library);
    }
}
