using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Users;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresProgramReminderRepositoryTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static readonly DateTime Start = new(2026, 12, 20, 19, 0, 0, DateTimeKind.Utc);

    private sealed record Seeded(UserProfile Profile, UserProfile Other, IptvChannel Channel);

    private async Task<Seeded> SeedAsync(CancellationToken cancellationToken)
    {
        var user = new User { Email = $"viewer-{Guid.NewGuid():N}@example.com", DisplayName = "Viewer" };
        var profile = new UserProfile { Name = "Viewer", UserId = user.Id };
        var other = new UserProfile { Name = "Other", UserId = user.Id };
        var playlist = new IptvPlaylist { Name = "Antenna" };
        var channel = new IptvChannel { ExternalChannelId = $"fox-{Guid.NewGuid():N}", Name = "FOX", ChannelNumber = "2.1", StreamUrl = "http://192.168.1.20:5004/auto/v2.1", PlaylistId = playlist.Id };
        playlist.Channels.Add(channel);
        await using var db = database.NewContext();
        db.AddRange(user, profile, other, playlist);
        await db.SaveChangesAsync(cancellationToken);
        return new Seeded(profile, other, channel);
    }

    private static ProgramReminder Reminder(Seeded seeded, DateTime start, string title = "The Simpsons", Guid? profileId = null) => new()
    {
        ProfileId = profileId ?? seeded.Profile.Id,
        ChannelId = seeded.Channel.Id,
        ProgramId = $"{title}-{start:HHmm}",
        Title = title,
        StartTime = start,
        EndTime = start.AddMinutes(30)
    };

    [Fact]
    public async Task Adding_the_same_programme_twice_keeps_one_reminder_with_its_channel_and_playlist()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);

        await using var db = database.NewContext();
        var repository = new ProgramReminderRepository(db);
        var first = await repository.AddOrGetAsync(Reminder(seeded, Start));
        var second = await repository.AddOrGetAsync(Reminder(seeded, Start));

        second.Id.Should().Be(first.Id);
        second.Channel?.Name.Should().Be("FOX");
        second.Channel?.Playlist.Name.Should().Be("Antenna");
        (await db.ProgramReminders.CountAsync(r => r.ProfileId == seeded.Profile.Id, cancellationToken)).Should().Be(1);
    }

    [Fact]
    public async Task A_profile_lists_only_its_own_reminders_that_have_not_ended_in_start_order()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        await using (var seed = database.NewContext())
        {
            seed.ProgramReminders.AddRange(
                Reminder(seeded, Start.AddHours(2), "Later"),
                Reminder(seeded, Start, "Sooner"),
                Reminder(seeded, Start.AddHours(-3), "Ended"),
                Reminder(seeded, Start, "Someone else's", seeded.Other.Id));
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var listed = await new ProgramReminderRepository(db).ListEndingAfterAsync(seeded.Profile.Id, Start.AddMinutes(-60));

        listed.Select(r => r.Title).Should().Equal("Sooner", "Later");
    }

    [Fact]
    public async Task Due_reminders_are_the_unsent_ones_starting_by_the_cutoff_and_marking_them_sends_them_once()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var sent = Reminder(seeded, Start.AddMinutes(-10), "Already sent");
        sent.NotifiedAt = Start.AddMinutes(-12);
        await using (var seed = database.NewContext())
        {
            seed.ProgramReminders.AddRange(Reminder(seeded, Start, "Due"), Reminder(seeded, Start.AddMinutes(5), "Not yet"), sent);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new ProgramReminderRepository(db);
        var due = (await repository.ListUnsentStartingByAsync(Start)).Where(r => r.ProfileId == seeded.Profile.Id).ToList();
        due.Select(r => r.Title).Should().Equal("Due");
        due[0].Channel?.Playlist.Name.Should().Be("Antenna");

        await repository.MarkNotifiedAsync(due.Select(r => r.Id).ToList(), Start);

        (await repository.ListUnsentStartingByAsync(Start)).Should().NotContain(r => r.ProfileId == seeded.Profile.Id);
    }

    [Fact]
    public async Task A_profile_deletes_only_its_own_reminders_and_ended_ones_are_cleared()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var cancellationToken = TestContext.Current.CancellationToken;
        var seeded = await SeedAsync(cancellationToken);
        var mine = Reminder(seeded, Start, "Mine");
        var theirs = Reminder(seeded, Start, "Theirs", seeded.Other.Id);
        var ended = Reminder(seeded, Start.AddDays(-3), "Ended");
        await using (var seed = database.NewContext())
        {
            seed.ProgramReminders.AddRange(mine, theirs, ended);
            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var db = database.NewContext();
        var repository = new ProgramReminderRepository(db);

        (await repository.DeleteAsync(seeded.Profile.Id, theirs.Id)).Should().BeFalse();
        (await repository.DeleteAsync(seeded.Profile.Id, mine.Id)).Should().BeTrue();
        (await repository.DeleteAsync(seeded.Profile.Id, mine.Id)).Should().BeFalse();
        await repository.DeleteEndedBeforeAsync(Start.AddDays(-1));

        var left = await db.ProgramReminders.AsNoTracking()
            .Where(r => r.ProfileId == seeded.Profile.Id || r.ProfileId == seeded.Other.Id)
            .Select(r => r.Title)
            .ToListAsync(cancellationToken);
        left.Should().Equal("Theirs");
    }
}
