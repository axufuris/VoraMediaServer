using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vora.Application.Settings;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Backups.Sections;

namespace Vora.Infrastructure.Tests.Backups;

public class VideoPeopleRestoreTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static VideoPeopleBackupSection Section(BackupTestWorld world) =>
        new(world.Db, Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(Path.GetTempPath(), "vora-no-such-folder") }));

    private static async Task<Guid> AddVideoAsync(BackupTestWorld world, string file)
    {
        var library = new MediaLibrary { Name = "Family", Type = LibraryType.HomeVideo };
        var video = new Movie { Title = "IMG_0001", LibraryId = library.Id, MediaParts = [new MediaPart { FilePath = file }] };
        world.Db.AddRange(library, video);
        await world.Db.SaveChangesAsync(Token);
        return video.Id;
    }

    [Fact]
    public async Task People_and_their_tags_follow_the_files_to_a_rebuilt_server()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var (beach, gone) = (await AddVideoAsync(source, "/media/beach.mov"), await AddVideoAsync(source, "/media/gone.mov"));
        var beachHere = await AddVideoAsync(target, "/media/beach.mov");
        var ada = new VideoPerson { Name = "Ada", NameKey = "ada", Birthday = new DateOnly(1950, 1, 2), Note = "Gran", PhotoUrl = "/api/artwork/custom/person_x.jpg" };
        source.Db.AddRange(ada, new VideoPersonTag { PersonId = ada.Id, MediaItemId = beach }, new VideoPersonTag { PersonId = ada.Id, MediaItemId = gone });
        await source.Db.SaveChangesAsync(Token);
        target.Db.AddRange(new VideoPerson { Name = "ADA", NameKey = "ada", PhotoUrl = "/api/artwork/custom/person_here.jpg" }, new VideoPerson { Name = "Old", NameKey = "old" });
        await target.Db.SaveChangesAsync(Token);

        var (_, result) = await BackupTestWorld.CopyAsync(Section(source), Section(target));

        var person = (await target.Db.VideoPeople.AsNoTracking().Include(p => p.Tags).ToListAsync(Token)).Should().ContainSingle().Subject;
        person.Should().BeEquivalentTo(new { ada.Id, Name = "Ada", Note = "Gran", ada.Birthday, PhotoUrl = "/api/artwork/custom/person_here.jpg" });
        person.Tags.Select(t => t.MediaItemId).Should().Equal(beachHere);
        result.RowsImported.Should().Be(1);
        result.Warnings.Should().ContainSingle(w => w.StartsWith("1 tagged video was skipped"));
    }

    [Fact]
    public async Task A_photo_that_is_not_on_this_server_is_not_pointed_at()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        source.Db.Add(new VideoPerson { Name = "Ada", NameKey = "ada", PhotoUrl = "/api/artwork/custom/person_x.jpg" });
        await source.Db.SaveChangesAsync(Token);

        await BackupTestWorld.CopyAsync(Section(source), Section(target));

        (await target.Db.VideoPeople.AsNoTracking().SingleAsync(Token)).PhotoUrl.Should().BeNull();
    }
}
