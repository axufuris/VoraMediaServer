using Vora.Application.Recommendations.Reading;
using Vora.Application.SmartLists;
using Vora.Plugins.Dtos;

namespace Vora.Application.Tests.Recommendations;

public class ReadingRowsTests
{
    private static readonly DateTime Now = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly List<ReadingTitle> _titles = [];
    private readonly List<ReadingMark> _marks = [];
    private readonly HashSet<Guid> _favoritePeople = [];
    private readonly Dictionary<Guid, List<Guid>> _nearest = [];

    private ReadingTitle Title(string title, string[]? topics = null, Guid[]? people = null, decimal? rating = null, ReadingShelfKind kind = ReadingShelfKind.Book, Guid? work = null, Guid? series = null, Guid? library = null)
    {
        var id = Guid.NewGuid();
        var made = new ReadingTitle(id, title, kind, library ?? Guid.Empty, work ?? id, series, rating, null, topics ?? [], people ?? []);
        _titles.Add(made);
        return made;
    }

    private List<ReadingTitle> Shelf(string name, int count, string[]? topics = null, Guid[]? people = null, decimal? rating = null) =>
        Enumerable.Range(1, count).Select(i => Title($"{name} {i}", topics, people, rating)).ToList();

    private void Mark(ReadingTitle title, int? daysAgo = 1, decimal? rating = null, bool favorite = false) =>
        _marks.Add(new ReadingMark(title.Id, daysAgo != null, daysAgo is { } days ? Now.AddDays(-days) : null, rating, rating == null ? null : Now, favorite));

    private ReadingTaste Taste(ReadingShelfKind kind = ReadingShelfKind.Book, Guid? library = null) => new(new ReadingFacts(_titles, _marks, _favoritePeople), kind, library);

    private async Task<Dictionary<string, List<string>>> RowsAsync(ReadingShelfKind kind = ReadingShelfKind.Book, Guid? library = null) =>
        (await ReadingRows.BuildAsync(Taste(kind, library), kind, id => Task.FromResult(_nearest.GetValueOrDefault(id) ?? [])))
            .ToDictionary(r => r.Title, r => r.LocalItemIds.Select(id => _titles.Single(t => t.Id == id).Title).ToList());

    [Fact]
    public async Task A_profile_that_has_marked_nothing_gets_no_rows()
    {
        Shelf("Sea", 10, rating: 8);

        (await RowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Titles_near_the_last_one_read_come_from_the_embeddings_and_leave_out_what_was_read()
    {
        var read = Title("The Paper Lighthouse");
        var near = Shelf("Near", 4);
        var alsoRead = Title("Also read");
        Mark(read, 1);
        Mark(alsoRead, 2, rating: 3);
        _nearest[read.Id] = [near[2].Id, alsoRead.Id, near[0].Id, near[1].Id, near[3].Id];

        var rows = await RowsAsync();

        rows.Keys.Should().Equal("Because you read The Paper Lighthouse");
        rows["Because you read The Paper Lighthouse"].Should().Equal("Near 3", "Near 1", "Near 2", "Near 4");
    }

    [Fact]
    public async Task Without_embeddings_alike_means_the_same_people_and_subjects()
    {
        var author = Guid.NewGuid();
        var read = Title("Harbor Lights", ["Sailing", "Mystery"], [author]);
        Shelf("Same author", 2, people: [author]);
        Shelf("Both subjects", 2, ["sailing", "mystery"]);
        Shelf("One subject", 3, ["Mystery"]);
        Shelf("Other", 30, ["Cooking"]);
        Mark(read);

        (await RowsAsync())["Because you read Harbor Lights"].Should().Equal("Same author 1", "Same author 2", "Both subjects 1", "Both subjects 2");
    }

    [Fact]
    public async Task A_finished_audiobook_says_listened_to_and_hides_the_ebook_of_the_same_work()
    {
        var (work, author) = (Guid.NewGuid(), Guid.NewGuid());
        var heard = Title("Salt Road", people: [author], kind: ReadingShelfKind.Audiobook, work: work);
        Title("Salt Road", people: [author], work: work);
        Shelf("More", 4, people: [author]);
        Mark(heard);

        (await RowsAsync())["Because you listened to Salt Road"].Should().Equal("More 1", "More 2", "More 3", "More 4");
    }

    [Fact]
    public void A_series_once_started_and_a_title_once_rated_are_seen_but_a_favorite_is_not()
    {
        var series = Guid.NewGuid();
        Mark(Title("Book one", series: series));
        Title("Book two", series: series);
        Mark(Title("Rated"), daysAgo: null, rating: 9);
        Mark(Title("Favorite"), daysAgo: null, favorite: true);
        Title("Elsewhere", library: Guid.NewGuid());

        Taste().Unread.Select(t => t.Title).Should().Equal("Elsewhere", "Favorite");
        Taste(library: Guid.Empty).Unread.Select(t => t.Title).Should().Equal("Favorite");
    }

    [Fact]
    public void Subjects_are_weighed_by_ratings_and_favorites_and_a_subject_most_titles_share_says_nothing()
    {
        Mark(Title("A", ["Fiction", "Mystery"]), rating: 9);
        Mark(Title("B", ["Fiction", "Sailing"]));
        Mark(Title("C", ["Fiction", "Horror"]), rating: 2);
        Mark(Title("D", ["Fiction", "Gardens"]), daysAgo: null, favorite: true);
        Shelf("Rest", 30, ["Fiction"]);

        Taste().TopTopics.Should().Equal("Gardens", "Mystery", "Sailing");
    }

    [Fact]
    public async Task Favorite_people_and_the_best_rated_have_rows_of_their_own()
    {
        var author = Guid.NewGuid();
        _favoritePeople.Add(author);
        Shelf("By them", 4, people: [author]);
        var best = Title("Best", rating: 9);
        Title("Good", rating: 7);

        var rows = await RowsAsync();

        rows.Keys.Should().Equal("More from your favorite authors", "Top rated you haven't read");
        rows["Top rated you haven't read"].Should().Equal(best.Title, "Good");
    }

    [Fact]
    public void A_row_shows_what_the_viewer_may_open_and_nothing_twice()
    {
        var ids = Enumerable.Range(0, 30).Select(_ => Guid.NewGuid()).ToList();
        var openable = ids.Skip(2).ToHashSet();
        RecommendationListDto Row(string title, int weight, IEnumerable<Guid> items, bool isAi = false) => new() { Title = title, Weight = weight, LocalItemIds = items.ToList(), IsAi = isAi };

        var shown = ReadingRows.Shown([Row("Second", 2, ids.Take(20)), Row("First", 1, ids.Take(10)), Row("Short", 3, ids.Skip(27).Take(3)), Row("Ai", 4, ids.Skip(29), isAi: true)], openable);

        shown.Select(r => (r.Title, r.Weight, r.LocalItemIds.Count)).Should().Equal(("First", 1, 8), ("Second", 2, 10), ("Ai", 3, 1));
        shown.SelectMany(r => r.LocalItemIds).Should().OnlyHaveUniqueItems().And.BeSubsetOf(openable);
    }

    [Fact]
    public void Picks_take_one_from_each_row_in_turn()
    {
        var (a, b, c, d) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        ReadingRows.Picks([[a, b, c], [a, d]], new HashSet<Guid> { a, b, c, d }, 3).Should().Equal(a, d, b);
        ReadingRows.Picks([[a, b, c], [a, d]], new HashSet<Guid> { b }, 3).Should().Equal(b);
    }
}
