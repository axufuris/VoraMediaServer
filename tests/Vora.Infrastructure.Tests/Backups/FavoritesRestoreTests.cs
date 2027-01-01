using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Actors;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Backups.Sections;

namespace Vora.Infrastructure.Tests.Backups;

public class FavoritesRestoreTests
{
    private static readonly Guid Profile = BackupTestWorld.ProfileId;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<(Guid Series, Guid Person)> AddPeopleAndSeriesAsync(BackupTestWorld world)
    {
        var series = new BookSeries { Name = "Tideline", MatchKey = "tideline" };
        var person = new Actor { Name = "Ada Salt" };
        world.Db.AddRange(series, person);
        await world.Db.SaveChangesAsync(Token);
        return (series.Id, person.Id);
    }

    [Fact]
    public async Task Favorites_follow_their_title_series_and_person_to_a_rebuilt_server()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var (series, person) = await AddPeopleAndSeriesAsync(source);
        var gone = new Actor { Name = "Gone" };
        source.Db.Add(gone);
        source.Db.ProfileFavorites.AddRange(
            new ProfileFavorite { ProfileId = Profile, MediaItemId = source.Matrix },
            new ProfileFavorite { ProfileId = Profile, BookSeriesId = series },
            new ProfileFavorite { ProfileId = Profile, ActorId = person },
            new ProfileFavorite { ProfileId = Profile, ActorId = gone.Id });
        await source.Db.SaveChangesAsync(Token);
        var (newSeries, newPerson) = await AddPeopleAndSeriesAsync(target);

        var (_, result) = await BackupTestWorld.CopyAsync(
            new ReadingBackupSection(source.Db, source.References),
            new ReadingBackupSection(target.Db, target.References));

        var restored = await target.Db.ProfileFavorites.AsNoTracking().ToListAsync(Token);
        restored.Select(f => (f.MediaItemId, f.BookSeriesId, f.ActorId)).Should().BeEquivalentTo(new (Guid?, Guid?, Guid?)[]
        {
            (target.Matrix, null, null),
            (null, newSeries, null),
            (null, null, newPerson)
        });
        result.Warnings.Should().ContainSingle(w => w.StartsWith("1 favorite was skipped because its item isn't on this server."));
    }
}
