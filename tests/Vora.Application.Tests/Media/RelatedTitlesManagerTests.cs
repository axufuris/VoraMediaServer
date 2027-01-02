using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Application.Media.Related;
using Vora.Application.Media.ViewModels;
using Vora.Application.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Media;

public class RelatedTitlesManagerTests
{
    private readonly IRelatedTitlesRepository _repository = Substitute.For<IRelatedTitlesRepository>();
    private readonly RelatedTitlesManager _manager;
    private readonly List<RelatedCollection> _collections = [];
    private readonly List<RelatedMember> _members = [];
    private readonly List<RelatedTitle> _similar = [];
    private readonly RelatedMember _second = Member(Guid.Empty, 2005);

    public RelatedTitlesManagerTests()
    {
        var calendar = Substitute.For<IServerCalendar>();
        calendar.TodayAsync().Returns(new DateOnly(2026, 12, 31));
        _manager = new RelatedTitlesManager(_repository, calendar);
        Subject(RelatedSubjectType.Movie);
        _repository.GetCollectionsAsync(default!, default!, default, default).ReturnsForAnyArgs(_collections);
        _repository.GetMembersAsync(default!, default!).ReturnsForAnyArgs(_members);
        _repository.GetSimilarAsync(default!, default!, default!, default).ReturnsForAnyArgs(call =>
            _similar.Where(t => !call.Arg<IReadOnlyCollection<Guid>>().Contains(t.Id)).ToList());
        _repository.GetTitlesAsync(default!, default).ReturnsForAnyArgs(call =>
            call.Arg<IReadOnlyCollection<Guid>>().Select(id => new LibraryItemVM { Id = id }).ToList());
        _repository.GetUpNextItemsAsync(default!).ReturnsForAnyArgs(call =>
            call.Arg<IReadOnlyCollection<Guid>>().Select(id => new UpNextItemVM { Id = id }).ToList());
    }

    private void Subject(RelatedSubjectType type) =>
        _repository.FindSubjectAsync(Arg.Any<Guid>()).Returns(new RelatedSubject(_second.Id, _second.Id, _second.TmdbId, LibraryType.Movie, type));

    private static RelatedMember Member(Guid collectionId, int year, bool isMovie = true, decimal order = 0) =>
        new(collectionId, Guid.NewGuid(), Guid.NewGuid().ToString("N"), isMovie, $"Film {year}", new DateOnly(year, 1, 1), DateTime.UtcNow, order);

    private RelatedCollection Collection(string title, CollectionSortOrder sort, params RelatedMember[] members)
    {
        var collection = new RelatedCollection(Guid.NewGuid(), title, sort);
        _collections.Add(collection);
        _members.AddRange(members.Append(_second).Select(m => m with { CollectionId = collection.Id }));
        return collection;
    }

    private Task<List<RelatedRowVM>> RowsAsync() => _manager.GetRowsAsync(_second.Id, null, MediaAccessFilter.Everything);

    [Fact]
    public async Task A_details_page_lists_the_rest_of_a_trilogy_in_release_order()
    {
        var first = Member(Guid.Empty, 2001);
        var third = Member(Guid.Empty, 2009);
        var trilogy = Collection("The Trilogy Collection", CollectionSortOrder.ReleaseDateAsc, third, first);

        var row = (await RowsAsync()).Should().ContainSingle().Subject;

        row.Title.Should().Be("More in The Trilogy Collection");
        row.Kind.Should().Be(RelatedRowKind.Collection);
        row.CollectionId.Should().Be(trilogy.Id);
        row.Items.Select(i => i.Id).Should().Equal(first.Id, third.Id);
    }

    [Theory]
    [InlineData(2, 2, false)]
    [InlineData(20, 20, false)]
    [InlineData(21, 20, true)]
    public async Task A_collection_has_more_only_when_its_row_leaves_titles_out(int others, int listed, bool hasMore)
    {
        Collection("Saga", CollectionSortOrder.ReleaseDateAsc, Enumerable.Range(1980, others).Select(year => Member(Guid.Empty, year)).ToArray());

        var row = (await RowsAsync()).Should().ContainSingle().Subject;

        row.Items.Should().HaveCount(listed);
        row.HasMore.Should().Be(hasMore);
    }

    [Fact]
    public async Task A_second_copy_left_out_of_a_full_row_is_not_more()
    {
        var films = Enumerable.Range(1980, 20).Select(year => Member(Guid.Empty, year)).ToList();
        Collection("Saga", CollectionSortOrder.ReleaseDateAsc, [.. films, films[3] with { Id = Guid.NewGuid() }]);

        (await RowsAsync()).Should().ContainSingle().Which.HasMore.Should().BeFalse();
    }

    [Fact]
    public async Task Up_next_starts_with_the_film_that_follows()
    {
        var first = Member(Guid.Empty, 2001);
        var third = Member(Guid.Empty, 2009);
        var director = Guid.NewGuid();
        Collection("The Trilogy", CollectionSortOrder.ReleaseDateDesc, first, third);
        _similar.AddRange([new RelatedTitle(first.Id, null), new RelatedTitle(director, null), new RelatedTitle(Guid.NewGuid(), null)]);
        var others = new List<RelatedListVM> { new() { Title = "More from this Director", Items = [new UpNextItemVM { Id = director }] } };

        var lists = await _manager.GetUpNextListsAsync(_second.Id, others, includeShows: false, MediaAccessFilter.Everything);

        lists.Select(l => l.Title).Should().Equal("More in The Trilogy", "More from this Director", "Similar Movies");
        lists[0].Items.Select(i => i.Id).Should().Equal(third.Id, first.Id);
        lists[2].Items.Select(i => i.Id).Should().Equal(_similar[2].Id);
    }

    [Fact]
    public async Task A_story_order_collection_follows_the_story()
    {
        var before = Member(Guid.Empty, 2015, order: 1);
        var after = Member(Guid.Empty, 1999, order: 9);
        _collections.Add(new RelatedCollection(Guid.NewGuid(), "Saga", CollectionSortOrder.Chronological));
        _members.AddRange(new[] { after, before, _second with { SortOrder = 5 } }.Select(m => m with { CollectionId = _collections[0].Id }));

        var lists = await _manager.GetUpNextListsAsync(_second.Id, [], includeShows: false, MediaAccessFilter.Everything);

        lists[0].Items.Select(i => i.Id).Should().Equal(after.Id, before.Id);
    }

    [Fact]
    public async Task No_more_than_three_collections_are_listed_and_one_that_adds_nothing_is_left_out()
    {
        var shared = Member(Guid.Empty, 2001);
        Collection("A", CollectionSortOrder.ReleaseDateAsc, shared);
        Collection("Only the same film", CollectionSortOrder.ReleaseDateAsc, shared);
        Collection("Nothing else in it", CollectionSortOrder.ReleaseDateAsc);
        Collection("B", CollectionSortOrder.ReleaseDateAsc, Member(Guid.Empty, 2002));
        Collection("C", CollectionSortOrder.ReleaseDateAsc, Member(Guid.Empty, 2003));
        Collection("D", CollectionSortOrder.ReleaseDateAsc, Member(Guid.Empty, 2004));

        (await RowsAsync()).Select(r => r.Title).Should().Equal("More in A", "More in B", "More in C");
    }

    [Fact]
    public async Task A_title_in_no_collection_still_gets_similar_titles()
    {
        _similar.Add(new RelatedTitle(Guid.NewGuid(), "77"));

        var row = (await RowsAsync()).Should().ContainSingle().Subject;

        row.Title.Should().Be("Similar Movies");
        row.Kind.Should().Be(RelatedRowKind.Similar);
        row.CollectionId.Should().BeNull();
    }

    [Fact]
    public async Task A_second_copy_of_a_film_is_listed_once_and_another_copy_of_this_one_never()
    {
        _similar.AddRange([new RelatedTitle(Guid.NewGuid(), "77"), new RelatedTitle(Guid.NewGuid(), "77"), new RelatedTitle(Guid.NewGuid(), _second.TmdbId)]);

        (await RowsAsync()).Should().ContainSingle().Which.Items.Select(i => i.Id).Should().Equal(_similar[0].Id);
    }

    [Fact]
    public async Task Titles_without_ids_are_told_apart_by_name_and_year()
    {
        var day = new DateOnly(2019, 7, 4);
        _similar.AddRange([
            new RelatedTitle(Guid.NewGuid(), null, "Beach Day", day),
            new RelatedTitle(Guid.NewGuid(), null, "beach day", day.AddDays(3)),
            new RelatedTitle(Guid.NewGuid(), null, "Beach Day", day.AddYears(1))]);

        (await RowsAsync()).Should().ContainSingle().Which.Items.Select(i => i.Id).Should().Equal(_similar[0].Id, _similar[2].Id);
    }

    [Fact]
    public async Task Another_copy_of_this_title_or_of_one_in_a_collection_row_is_not_similar()
    {
        var day = new DateOnly(2019, 7, 4);
        _repository.FindSubjectAsync(Arg.Any<Guid>()).Returns(new RelatedSubject(_second.Id, _second.Id, null, LibraryType.HomeVideo, RelatedSubjectType.Movie, "Beach Day", day));
        Collection("Summer", CollectionSortOrder.ReleaseDateAsc, Member(Guid.Empty, 2019) with { TmdbId = null, Title = "Boat Trip" });
        _similar.AddRange([new RelatedTitle(Guid.NewGuid(), null, "Beach Day", day), new RelatedTitle(Guid.NewGuid(), null, "Boat Trip", day), new RelatedTitle(Guid.NewGuid(), null, "Campfire", day)]);

        (await RowsAsync())[^1].Items.Select(i => i.Id).Should().Equal(_similar[2].Id);
    }

    [Fact]
    public async Task Two_films_with_ids_of_their_own_are_both_listed_when_they_share_a_name_and_year()
    {
        var day = new DateOnly(2019, 7, 4);
        _similar.AddRange([new RelatedTitle(Guid.NewGuid(), "77", "Twins", day), new RelatedTitle(Guid.NewGuid(), "78", "Twins", day)]);

        (await RowsAsync()).Should().ContainSingle().Which.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task A_large_collection_is_cut_around_this_title()
    {
        var films = Enumerable.Range(1950, 50).Select(year => Member(Guid.Empty, year)).ToArray();
        var next = Member(Guid.Empty, 2006);
        Collection("Everything", CollectionSortOrder.ReleaseDateAsc, [.. films, next]);

        var items = (await RowsAsync())[0].Items;

        items.Should().HaveCount(RelatedTitlesManager.MaxTitles);
        items[0].Id.Should().Be(next.Id);
    }

    [Fact]
    public async Task An_episode_gets_rows_only_for_a_client_that_can_open_a_show()
    {
        Subject(RelatedSubjectType.Episode);
        Collection("Crime", CollectionSortOrder.ReleaseDateAsc, Member(Guid.Empty, 2010, isMovie: false));

        (await _manager.GetUpNextListsAsync(_second.Id, [], includeShows: false, MediaAccessFilter.Everything)).Should().BeEmpty();
        (await _manager.GetUpNextListsAsync(_second.Id, [], includeShows: true, MediaAccessFilter.Everything)).Should().ContainSingle();
    }

    [Fact]
    public async Task A_client_that_cannot_open_a_show_is_never_sent_one_after_a_film()
    {
        var film = Member(Guid.Empty, 2010);
        Collection("Crime", CollectionSortOrder.ReleaseDateAsc, Member(Guid.Empty, 2011, isMovie: false), film);

        var lists = await _manager.GetUpNextListsAsync(_second.Id, [], includeShows: false, MediaAccessFilter.Everything);

        lists.Should().ContainSingle().Which.Items.Select(i => i.Id).Should().Equal(film.Id);
    }

    [Fact]
    public async Task A_show_page_asking_what_to_play_gets_no_rows()
    {
        Subject(RelatedSubjectType.Show);

        await _manager.GetUpNextListsAsync(_second.Id, [], includeShows: true, MediaAccessFilter.Everything);

        await _repository.DidNotReceiveWithAnyArgs().GetCollectionsAsync(default!, default!, default, default);
        await _repository.DidNotReceiveWithAnyArgs().GetSimilarAsync(default!, default!, default!, default);
    }
}
