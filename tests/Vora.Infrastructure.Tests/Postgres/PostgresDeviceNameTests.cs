using Microsoft.EntityFrameworkCore;
using Vora.Application.Streaming;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Streaming;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresDeviceNameTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Saved_codes_become_names_and_a_nickname_is_what_the_dashboard_and_history_show()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var ct = TestContext.Current.CancellationToken;
        await using var db = database.NewContext();
        var tag = Guid.NewGuid().ToString("N")[..8];
        var library = new MediaLibrary { Name = "Films " + tag, Type = LibraryType.Movie, FolderPaths = ["/films"] };
        var movie = new Movie { Title = "Film " + tag, LibraryId = library.Id };
        var account = new User { Email = tag + "@example.com", DisplayName = "Sam" };
        var profile = new UserProfile { Name = "Sam", UserId = account.Id };
        var roku = new ClientDevice { DeviceId = "roku-" + tag, ClientName = "Vora Roku", DeviceName = "75S431", DeviceType = "Roku" };
        var named = new ClientDevice { DeviceId = "phone-" + tag, ClientName = "Vora iOS", DeviceName = "iPhone (iPhone16,1)", DeviceType = "iPhone", Nickname = "Kitchen " + tag };
        StreamSession Playing(ClientDevice device) => new()
        {
            MediaItemId = movie.Id, UserId = account.Id, UserProfileId = profile.Id, ClientDeviceId = device.Id,
            Strategy = "DirectPlay", VideoStrategy = "DirectPlay", AudioStrategy = "DirectPlay", SubtitleStrategy = "None",
            StartedAt = DateTime.UtcNow.AddMinutes(-20), LastPingAt = DateTime.UtcNow, CurrentPosition = 900
        };
        db.AddRange(library, movie, account, profile, roku, named, Playing(roku), Playing(named));
        await db.SaveChangesAsync(ct);

        (await new DeviceRepository(db).UseReadableNamesAsync()).Should().BeGreaterThanOrEqualTo(2);
        (await new DeviceRepository(db).UseReadableNamesAsync()).Should().Be(0);

        var names = await db.ClientDevices.AsNoTracking().Where(d => d.DeviceId.EndsWith(tag)).Select(d => d.DeviceName).ToListAsync(ct);
        names.Should().BeEquivalentTo("TCL Roku TV (75S431)", "iPhone 15 Pro");

        var streams = new StreamRepository(db);
        var playing = (await streams.GetNowPlayingSessionsAsync(DateTime.UtcNow.AddMinutes(-1))).Where(s => s.MediaId == movie.Id);
        playing.Select(s => s.DeviceName).Should().BeEquivalentTo("TCL Roku TV (75S431)", "Kitchen " + tag);

        await db.StreamSessions.Where(s => s.MediaItemId == movie.Id).ExecuteUpdateAsync(s => s.SetProperty(x => x.EndedAt, DateTime.UtcNow), ct);
        var (history, _) = await streams.GetGroupedHistoryAsync(new StreamHistoryQuery(1, 25, "Kitchen " + tag, null, TimeZoneInfo.Utc, [], []));
        history.Should().ContainSingle().Which.Player.Should().Be("Kitchen " + tag);
    }
}
