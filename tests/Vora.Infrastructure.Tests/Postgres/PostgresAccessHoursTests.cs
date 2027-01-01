using Vora.Application.Users.AccessHours;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresAccessHoursTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static ProfileAccessSchedule Saturday() => new() { DayOfWeek = DayOfWeek.Saturday, StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(20), TimeZone = "America/Chicago" };

    private static UserProfile Profile(User account, string name, bool isMain = false)
    {
        var profile = new UserProfile { Name = name, UserId = account.Id, IsAdmin = isMain };
        profile.AccessSchedules.Add(Saturday());
        return profile;
    }

    [Fact]
    public async Task Every_profile_with_hours_is_read_but_an_accounts_main_one()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var admin = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Admin", IsAdmin = true };
        var member = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Member" };
        var adminMain = Profile(admin, "Admin", isMain: true);
        var adminKid = Profile(admin, "Kid");
        var memberMain = Profile(member, "Member", isMain: true);
        db.AddRange(admin, member, adminMain, adminKid, memberMain);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        var read = await new UserRepository(db).GetProfileHoursAsync();

        read.Select(window => window.ProfileId).Should().Contain(adminKid.Id).And.NotContain([adminMain.Id, memberMain.Id]);
        var named = await new UserRepository(db).GetProfilesWithHoursAsync();
        named.Should().Contain(new ProfileWithHours(adminKid.Id, "Kid", admin.Id, "Admin")).And.NotContain(profile => profile.ProfileId == memberMain.Id);
        read.Single(window => window.ProfileId == adminKid.Id).Should().Be(new ProfileHoursWindow(adminKid.Id, "Kid", DayOfWeek.Saturday, TimeSpan.FromHours(8), TimeSpan.FromHours(20), "America/Chicago"));
    }

    [Fact]
    public async Task Only_the_streams_still_playing_of_the_named_profiles_are_found()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var account = new User { Email = $"{Guid.NewGuid():N}@example.com", DisplayName = "Member" };
        var kid = Profile(account, "Kid");
        var parent = Profile(account, "Parent");
        var library = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, FolderPaths = ["/movies"] };
        var movie = new Movie { Title = "Arrival", LibraryId = library.Id };
        var device = new ClientDevice { DeviceId = Guid.NewGuid().ToString("N"), ClientName = "Vora", DeviceName = "TV" };
        StreamSession Play(UserProfile profile, DateTime? endedAt = null) => new() { MediaItemId = movie.Id, MediaPartId = Guid.NewGuid(), UserId = account.Id, UserProfileId = profile.Id, ClientDeviceId = device.Id, EndedAt = endedAt };
        var playing = Play(kid);
        db.AddRange(account, kid, parent, library, movie, device, playing, Play(kid, DateTime.UtcNow), Play(parent));
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await new StreamRepository(db).GetActiveSessionsOfProfilesAsync([kid.Id])).Should().Equal((playing.Id, kid.Id));
    }
}
