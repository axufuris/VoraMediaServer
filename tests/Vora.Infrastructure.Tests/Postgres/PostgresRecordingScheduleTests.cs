using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Users;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRecordingScheduleTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private sealed record Seeded(UserProfile Profile, IptvChannel Channel);

    private async Task<Seeded> SeedAsync(CancellationToken cancellationToken)
    {
        var user = new User { Email = $"viewer-{Guid.NewGuid():N}@example.com", DisplayName = "Viewer" };
        var profile = new UserProfile { Name = "Viewer", UserId = user.Id };
        var playlist = new IptvPlaylist { Name = "Movies" };
        var channel = new IptvChannel { ExternalChannelId = $"action-{Guid.NewGuid():N}", Name = "50 Cent Action", StreamUrl = "https://iptv.example.com/action.m3u8", PlaylistId = playlist.Id };
        playlist.Channels.Add(channel);
        await using var db = database.NewContext();
        db.AddRange(user, profile, playlist);
        await db.SaveChangesAsync(cancellationToken);
        return new Seeded(profile, channel);
    }

    private static IptvRecordingSchedule Schedule(Seeded seeded, string title, string? programId, bool isSeries, bool isActive = true) => new()
    {
        UserId = seeded.Profile.UserId,
        ProfileId = seeded.Profile.Id,
        ChannelId = seeded.Channel.Id,
        Title = title,
        ProgramId = programId,
        IsSeriesRecording = isSeries,
        IsActive = isActive
    };

    private static IptvRecordingSession Session(IptvRecordingSchedule schedule, string programId, IptvRecordingSessionStatus status) => new()
    {
        ScheduleId = schedule.Id,
        Title = schedule.Title,
        ExternalProgramId = programId,
        StartTime = DateTime.UtcNow.AddHours(-1),
        EndTime = DateTime.UtcNow.AddHours(1),
        Status = status
    };

    [Fact]
    public async Task A_profile_never_lists_a_recording_it_dismissed()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var schedule = Schedule(seeded, "Cold Pursuit", null, isSeries: true);
        await using (var seed = database.NewContext())
        {
            seed.IptvRecordingSchedules.Add(schedule);
            seed.IptvRecordingSessions.AddRange(
                Session(schedule, "kept", IptvRecordingSessionStatus.Completed),
                Session(schedule, "dismissed", IptvRecordingSessionStatus.Dismissed));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var listed = await new IptvRepository(db).GetSessionsForProfileAsync(seeded.Profile.Id);

        listed.Select(s => s.ExternalProgramId).Should().Equal("kept");
    }

    [Fact]
    public async Task An_episode_already_being_recorded_finds_its_schedule()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var recording = Schedule(seeded, "Cold Pursuit", "cold-pursuit", isSeries: false);
        await using (var seed = database.NewContext())
        {
            seed.IptvRecordingSchedules.Add(recording);
            seed.IptvRecordingSessions.Add(Session(recording, "cold-pursuit", IptvRecordingSessionStatus.Recording));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var found = await new IptvRepository(db).FindActiveScheduleAsync(seeded.Profile.Id, seeded.Channel.Id, "Cold Pursuit", "cold-pursuit", isSeries: false);

        found?.Id.Should().Be(recording.Id);
    }

    [Theory]
    [InlineData(IptvRecordingSessionStatus.Completed)]
    [InlineData(IptvRecordingSessionStatus.Dismissed)]
    [InlineData(IptvRecordingSessionStatus.Cancelled)]
    public async Task An_episode_no_longer_being_recorded_gets_a_new_schedule(IptvRecordingSessionStatus status)
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var earlier = Schedule(seeded, "Cold Pursuit", "cold-pursuit", isSeries: false);
        await using (var seed = database.NewContext())
        {
            seed.IptvRecordingSchedules.Add(earlier);
            seed.IptvRecordingSessions.Add(Session(earlier, "cold-pursuit", status));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var found = await new IptvRepository(db).FindActiveScheduleAsync(seeded.Profile.Id, seeded.Channel.Id, "Cold Pursuit", "cold-pursuit", isSeries: false);

        found.Should().BeNull();
    }

    [Fact]
    public async Task A_series_is_found_by_its_title_whatever_the_case_and_only_while_active()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var series = Schedule(seeded, "Police Pursuits", null, isSeries: true);
        var stopped = Schedule(seeded, "Traitor", null, isSeries: true, isActive: false);
        await using (var seed = database.NewContext())
        {
            seed.IptvRecordingSchedules.AddRange(series, stopped);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new IptvRepository(db);

        (await repository.FindActiveScheduleAsync(seeded.Profile.Id, seeded.Channel.Id, " police pursuits ", null, isSeries: true))?.Id.Should().Be(series.Id);
        (await repository.FindActiveScheduleAsync(seeded.Profile.Id, seeded.Channel.Id, "Traitor", null, isSeries: true)).Should().BeNull();
    }
}
