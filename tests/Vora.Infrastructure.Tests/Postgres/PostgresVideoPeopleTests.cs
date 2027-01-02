using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Media;
using Vora.Application.Media.HomeVideos;
using Vora.Application.VideoPeople;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresVideoPeopleTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly MediaAccessFilter Everything = new() { HasAllLibraryAccess = true };
    private readonly string _mark = "p" + Guid.NewGuid().ToString("N")[..10];

    private static CancellationToken Stop => TestContext.Current.CancellationToken;

    private VideoPerson Person(string name) => new() { Name = $"{name} {_mark}", NameKey = VideoPersonName.KeyOf($"{name} {_mark}") };

    private MediaLibrary Library(LibraryType type = LibraryType.HomeVideo) => new() { Name = "Family", Type = type, FolderPaths = ["/" + _mark] };

    private static Movie Video(MediaLibrary library, string title, int year = 2019, string? rating = null) =>
        new() { Title = title, SortTitle = title, LibraryId = library.Id, ReleaseDate = new DateOnly(year, 7, 4), ContentRating = rating };

    private static VideoPersonTag Tag(VideoPerson person, Movie video) => new() { PersonId = person.Id, MediaItemId = video.Id };

    private static MediaAccessFilter Only(MediaLibrary library) => new() { HasAllLibraryAccess = false, AllowedLibraryIds = [library.Id] };

    [Fact]
    public async Task People_count_and_show_only_the_videos_a_viewer_can_open()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var (family, hidden) = (Library(), Library());
        var (older, newer, trashed, secret) = (Video(family, "Old", 2001), Video(family, "New", 2020), Video(family, "Trash"), Video(hidden, "Secret", 2022));
        trashed.MissingSince = DateTime.UtcNow;
        var (often, once, never) = (Person("Ada"), Person("Ben"), Person("Cleo"));
        db.AddRange(family, hidden, older, newer, trashed, secret, often, once, never,
            Tag(often, older), Tag(often, newer), Tag(often, trashed), Tag(often, secret), Tag(once, secret));
        await db.SaveChangesAsync(Stop);
        var repository = new VideoPeopleRepository(db);

        var limited = await repository.ListAsync(Only(family), null, includeWithoutVideos: false, Stop);
        limited.Should().ContainSingle(p => p.Id == often.Id).Which.VideoCount.Should().Be(2);
        limited.Should().NotContain(p => p.Id == once.Id || p.Id == never.Id);

        var all = await repository.ListAsync(Everything, null, includeWithoutVideos: true, Stop);
        all.Where(p => p.Name.Contains(_mark)).Select(p => p.VideoCount).Should().Equal(3, 1, 0);
        (await repository.ListAsync(Everything, hidden.Id, includeWithoutVideos: false, Stop)).Select(p => p.Id).Should().BeEquivalentTo([often.Id, once.Id]);

        (await repository.GetVideosAsync(often.Id, null, Only(family), Stop)).Select(v => v.Title).Should().Equal("New", "Old");
        (await repository.GetVideosAsync(often.Id, Guid.NewGuid(), Everything, Stop)).Select(v => v.Title).Should().Equal("Secret", "New", "Old");
    }

    [Fact]
    public async Task Search_finds_people_by_any_word_and_never_one_the_viewer_has_no_video_of()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var (family, hidden) = (Library(), Library());
        var (seen, secret) = (Video(family, "Seen"), Video(hidden, "Secret"));
        var (ada, ben) = (Person("Ada"), Person("Ben"));
        db.AddRange(family, hidden, seen, secret, ada, ben, Tag(ada, seen), Tag(ada, secret), Tag(ben, secret));
        await db.SaveChangesAsync(Stop);
        var search = new SearchRepository(db);

        var found = await search.SearchVideoPeopleAsync(_mark, 10, Only(family), Stop);
        found.Should().ContainSingle().Which.Should().BeEquivalentTo(new { ada.Id, VideoCount = 1 });
        (await search.SearchVideoPeopleAsync($"{_mark} ada", 10, Everything, Stop)).Should().ContainSingle(p => p.Id == ada.Id);
    }

    [Fact]
    public async Task Tags_are_added_and_removed_on_many_videos_and_only_on_other_videos()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var (family, films) = (Library(), Library(LibraryType.Movie));
        var (one, two, film) = (Video(family, "One"), Video(family, "Two"), Video(films, "Film"));
        var (ada, ben) = (Person("Ada"), Person("Ben"));
        db.AddRange(family, films, one, two, film, ada, ben, Tag(ada, one), Tag(ben, two));
        await db.SaveChangesAsync(Stop);
        db.ChangeTracker.Clear();
        var repository = new VideoPeopleRepository(db);

        (await repository.ChangeTagsAsync([one.Id, two.Id], [ada.Id], [ben.Id], Stop)).Should().BeTrue();
        (await repository.ChangeTagsAsync([one.Id, film.Id], [ben.Id], [], Stop)).Should().BeFalse();
        (await repository.ChangeTagsAsync([one.Id], [Guid.NewGuid()], [], Stop)).Should().BeFalse();

        var media = MediaPeople(db);
        var tags = await media.GetVideoPersonIdsAsync(family.Id);
        tags[one.Id].Should().Equal(ada.Id);
        tags[two.Id].Should().Equal(ada.Id);
        (await media.GetPeopleInVideoAsync(one.Id)).Should().ContainSingle().Which.Name.Should().Be(ada.Name);
        (await media.GetPeopleInVideoAsync(film.Id)).Should().BeEmpty();
    }

    [Fact]
    public async Task A_name_is_taken_whatever_its_case()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var repository = new VideoPeopleRepository(db);
        var ada = Person("Ada");

        (await repository.AddAsync(ada, Stop)).Should().BeTrue();
        (await repository.AddAsync(Person("ADA"), Stop)).Should().BeFalse();
        (await repository.FindIdByNameAsync($" aDa  {_mark}", Stop)).Should().Be(ada.Id);
    }

    [Fact]
    public async Task Merging_people_keeps_every_tag_once_and_fills_in_what_was_missing()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var family = Library();
        var (one, two) = (Video(family, "One"), Video(family, "Two"));
        var (kept, duplicate) = (Person("Ada"), Person("Adah"));
        kept.Note = "Keep me";
        duplicate.Note = "Not me";
        duplicate.PhotoUrl = "/api/artwork/custom/person_a.jpg";
        db.AddRange(family, one, two, kept, duplicate, Tag(kept, one), Tag(duplicate, one), Tag(duplicate, two));
        await db.SaveChangesAsync(Stop);

        await new VideoPeopleRepository(db).MergeAsync(kept.Id, duplicate.Id, Stop);

        var people = await db.VideoPeople.AsNoTracking().Include(p => p.Tags).Where(p => p.Name.Contains(_mark)).ToListAsync(Stop);
        var merged = people.Should().ContainSingle().Subject;
        merged.Should().BeEquivalentTo(new { kept.Id, Note = "Keep me", PhotoUrl = "/api/artwork/custom/person_a.jpg" });
        merged.Tags.Select(t => t.MediaItemId).Should().BeEquivalentTo([one.Id, two.Id]);
    }

    [Fact]
    public async Task Tags_follow_a_video_through_joining_and_splitting_its_versions()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var family = Library();
        var (kept, duplicate) = (Video(family, "Beach"), Video(family, "Beach"));
        var small = new MediaPart { FilePath = $"/{_mark}/small.mkv", Resolution = "1080p" };
        kept.MediaParts = [new MediaPart { FilePath = $"/{_mark}/large.mkv", Resolution = "2160p" }];
        duplicate.MediaParts = [small];
        var (ada, ben) = (Person("Ada"), Person("Ben"));
        db.AddRange(family, kept, duplicate, ada, ben, Tag(ada, kept), Tag(ada, duplicate), Tag(ben, duplicate));
        await db.SaveChangesAsync(Stop);
        var versions = new HomeVideoVersionRepository(db);

        await versions.MergeAsync(kept.Id, duplicate.Id, "Beach");
        (await MediaPeople(db).GetVideoPersonIdsAsync(family.Id))[kept.Id].Should().BeEquivalentTo([ada.Id, ben.Id]);

        var added = await versions.SplitAsync(kept.Id, [new HomeVideoToAdd(small.Id, "Beach", null)]);
        var tags = await MediaPeople(db).GetVideoPersonIdsAsync(family.Id);
        tags[added[0]].Should().BeEquivalentTo([ada.Id, ben.Id]);
        tags[kept.Id].Should().BeEquivalentTo([ada.Id, ben.Id]);
    }

    private static MediaRepository MediaPeople(VoraDbContext db) => new(NullLogger<MediaRepository>.Instance, db);
}
