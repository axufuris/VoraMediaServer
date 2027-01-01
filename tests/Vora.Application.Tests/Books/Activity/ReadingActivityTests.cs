using NSubstitute;
using Vora.Application.Books;
using Vora.Application.Books.Activity;
using Vora.Application.Books.Stats;
using Vora.Application.Books.ViewModels;
using Vora.Application.Comics;
using Vora.Application.Comics.ViewModels;
using Vora.Application.Media;

namespace Vora.Application.Tests.Books.Activity;

public class ReadingActivityTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly ReadingDevice Tablet = new("t1", "Vora for Android", "Tablet");

    private readonly Clock _clock = new();
    private readonly ReadingActivity _activity;
    private readonly IReadingActivityRepository _repository = Substitute.For<IReadingActivityRepository>();
    private readonly IBookRepository _books = Substitute.For<IBookRepository>();
    private readonly IComicRepository _comics = Substitute.For<IComicRepository>();
    private readonly Guid _sam = Guid.NewGuid();
    private readonly Guid _ebook = Guid.NewGuid();
    private readonly Guid _audiobook = Guid.NewGuid();
    private readonly Guid _issue = Guid.NewGuid();
    private readonly Guid _work = Guid.NewGuid();

    public ReadingActivityTests()
    {
        _activity = new ReadingActivity(_clock);
        _repository.GetProfileNamesAsync(default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new Dictionary<Guid, string> { [_sam] = "Sam" });
        _repository.GetWorksAsync(default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(new Dictionary<Guid, Guid> { [_ebook] = _work, [_audiobook] = _work });
        _repository.GetChapterTitleAsync(_audiobook, 70, Arg.Any<CancellationToken>()).Returns("Chapter 2");
        _books.GetItemsAsync(default!, default, default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs(
        [
            new BookListItemVM { Id = _ebook, Title = "Salt", Authors = "Ada Example" },
            new BookListItemVM { Id = _audiobook, Title = "Salt", Authors = "Ada Example", LengthSeconds = 700 }
        ]);
        _comics.GetIssueItemsAsync(default!, default, default!, Arg.Any<CancellationToken>()).ReturnsForAnyArgs([new ComicIssueListItemVM { Id = _issue, Title = "Comet #1", SeriesTitle = "Comet", PageCount = 20 }]);
    }

    private ReadingMoment Reading(Guid item, ReadingKind kind, ReadingDevice? device = null) => new() { ProfileId = _sam, ItemId = item, Kind = kind, Device = device ?? Tablet, Progress = 0.1 };

    private Task<List<ReadingNowVM>> NowAsync() => new ReadingNowManager(_activity, _repository, _books, _comics).ListAsync(TestContext.Current.CancellationToken);

    [Fact]
    public void Reading_is_shown_for_minutes_after_a_page_and_listening_only_while_places_keep_coming()
    {
        _activity.Note(Reading(_ebook, ReadingKind.EBook));
        _activity.Note(Reading(_audiobook, ReadingKind.Audiobook));

        _clock.Now += TimeSpan.FromSeconds(76);
        _activity.Current().Select(m => m.ItemId).Should().Equal(_ebook);
        _clock.Now += TimeSpan.FromMinutes(4);
        _activity.Current().Should().BeEmpty();
    }

    [Fact]
    public void A_place_saved_late_says_when_it_was_read_and_never_replaces_a_newer_one()
    {
        _activity.Note(Reading(_ebook, ReadingKind.EBook), secondsAgo: 3600);
        _activity.Current().Should().BeEmpty();

        _activity.Note(Reading(_issue, ReadingKind.Comic));
        _activity.Note(Reading(_ebook, ReadingKind.EBook), secondsAgo: 60);
        _activity.Current().Select(m => m.ItemId).Should().Equal(_issue);
    }

    [Fact]
    public async Task A_device_shows_the_book_it_reads_now_and_two_devices_show_both()
    {
        _activity.Note(Reading(_ebook, ReadingKind.EBook));
        _activity.Note(Reading(_issue, ReadingKind.Comic) with { PageIndex = 4, Voice = "Iris" });
        _activity.Note(Reading(_ebook, ReadingKind.EBook, new ReadingDevice(null, "KOReader", "Kobo")) with { Place = EbookPlaceSummary.Of("""{"href":"one.xhtml","title":"The Mine","locations":{"position":12}}""") });

        (await NowAsync()).Should().BeEquivalentTo(
        [
            new { Kind = ReadingKind.Comic, Title = "Comet #1", Detail = (string?)"Comet", UserName = "Sam", DeviceName = (string?)"Tablet", Page = (int?)5, PageCount = (int?)20, Chapter = (string?)null, IsReadAlong = true, Voice = (string?)"Iris" },
            new { Kind = ReadingKind.EBook, Title = "Salt", Detail = (string?)"Ada Example", UserName = "Sam", DeviceName = (string?)"Kobo", Page = (int?)12, PageCount = (int?)null, Chapter = (string?)"The Mine", IsReadAlong = false, Voice = (string?)null }
        ]);
    }

    [Fact]
    public async Task Read_along_is_one_row_and_the_same_audiobook_elsewhere_is_its_own()
    {
        var listening = Reading(_audiobook, ReadingKind.Audiobook) with { PositionSeconds = 70, PlaybackSpeed = 1.25 };
        _activity.Note(Reading(_ebook, ReadingKind.EBook));
        _activity.Note(listening);
        (await NowAsync()).Should().ContainSingle().Which.Should().BeEquivalentTo(new { Kind = ReadingKind.EBook, IsReadAlong = true, PlaybackSpeed = (double?)1.25 });

        _activity.Note(listening with { Device = new ReadingDevice("p1", "Vora for iPhone", "Phone") });
        (await NowAsync()).Should().HaveCount(2).And.ContainEquivalentOf(new { Kind = ReadingKind.Audiobook, IsReadAlong = false, Chapter = "Chapter 2", PositionSeconds = (double?)70, LengthSeconds = (double?)700 });
    }

    [Fact]
    public async Task Nobody_reading_asks_the_database_nothing()
    {
        (await NowAsync()).Should().BeEmpty();
        await _repository.DidNotReceiveWithAnyArgs().GetProfileNamesAsync(default!, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData(null)]
    public void What_is_no_locator_says_nothing(string? locator) => EbookPlaceSummary.Of(locator).Should().BeNull();

    [Fact]
    public void A_summary_keeps_the_place_and_drops_the_words_of_the_book() =>
        EbookPlaceSummary.Of("""{"href":"two.xhtml","title":"Two\nlines","text":{"highlight":"secret words"},"locations":{"position":3,"progression":0.5,"totalProgression":"x"}}""")
            .Should().Be(new EbookPlaceSummary("two.xhtml", "Twolines", 3, 0.5));
}
