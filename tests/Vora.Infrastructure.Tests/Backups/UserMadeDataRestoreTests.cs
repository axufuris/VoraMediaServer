using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vora.Application.Settings;
using Vora.Domain.Entities.Collections;
using Vora.Domain.Entities.Iptv;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Backups.Sections;

namespace Vora.Infrastructure.Tests.Backups;

public sealed class UserMadeDataRestoreTests : IDisposable
{
    private static readonly Guid Profile = BackupTestWorld.ProfileId;
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "vora-dvr-" + Guid.NewGuid().ToString("N"));

    private string Recordings => Path.Combine(_scratch, "dvr");

    public void Dispose()
    {
        if (Directory.Exists(_scratch)) Directory.Delete(_scratch, recursive: true);
    }

    private DvrRecordingsBackupSection DvrSection(BackupTestWorld world) =>
        new(world.Db, Options.Create(new StoragePathsOptions { IptvDvr = Recordings }));

    private static async Task<string> WriteRecordingAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        await File.WriteAllBytesAsync(path, new byte[16], TestContext.Current.CancellationToken);
        return path;
    }

    private static async Task<Dictionary<string, Guid>> AddFinishedRecordingsAsync(BackupTestWorld source, BackupTestWorld target, params string[] files)
    {
        var scheduleId = Guid.NewGuid();
        foreach (var world in new[] { source, target })
        {
            world.Db.IptvRecordingSchedules.Add(new IptvRecordingSchedule { Id = scheduleId, Title = "News", UserId = BackupTestWorld.UserId, ProfileId = Profile, ChannelId = Guid.NewGuid() });
            await world.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }
        var ids = new Dictionary<string, Guid>();
        foreach (var file in files)
        {
            var session = new IptvRecordingSession { Title = "News", ScheduleId = scheduleId, Status = IptvRecordingSessionStatus.Completed, OutputFilePath = file };
            source.Db.IptvRecordingSessions.Add(session);
            ids[file] = session.Id;
        }
        await source.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        target.Db.ChangeTracker.Clear();
        return ids;
    }

    private static GeneratedMix Mix(GeneratedMixKind kind, int slot, params Guid[] tracks) => new()
    {
        ProfileId = Profile,
        Name = $"{kind} {slot}",
        Kind = kind,
        Slot = slot,
        TrackOrder = tracks.ToList()
    };

    [Fact]
    public async Task Requested_ai_playlists_and_blends_follow_their_songs_and_mixes_Vora_rebuilds_are_left_alone()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var workout = Mix(GeneratedMixKind.Requested, 1, source.ParanoidAndroid, source.OnlyOnSource);
        workout.Prompt = "Energizing workout beats";
        var blend = Mix(GeneratedMixKind.Blend, 1, source.ParanoidAndroid);
        blend.PartnerProfileId = Guid.NewGuid();
        source.Db.GeneratedMixes.AddRange(workout, blend, Mix(GeneratedMixKind.DailyMix, 1, source.ParanoidAndroid));
        await source.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var daily = Mix(GeneratedMixKind.DailyMix, 1, target.ParanoidAndroid);
        target.Db.GeneratedMixes.AddRange(daily, Mix(GeneratedMixKind.Requested, 9, target.ParanoidAndroid));
        await target.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        target.Db.ChangeTracker.Clear();

        var (_, result) = await BackupTestWorld.CopyAsync(
            new AiPlaylistsBackupSection(source.Db, source.References),
            new AiPlaylistsBackupSection(target.Db, target.References));

        var mixes = await target.Db.GeneratedMixes.AsNoTracking().ToListAsync(TestContext.Current.CancellationToken);
        mixes.Select(m => m.Id).Should().BeEquivalentTo(new[] { daily.Id, workout.Id });
        var restored = mixes.Single(m => m.Id == workout.Id);
        restored.TrackOrder.Should().Equal(target.ParanoidAndroid);
        restored.Prompt.Should().Be("Energizing workout beats");
        result.Warnings.Should().Contain(w => w.StartsWith("1 AI playlist song was skipped because its item isn't on this server."));
        result.Warnings.Should().Contain(w => w.StartsWith("1 AI playlist was skipped because its profile isn't on this server."));
    }

    [Fact]
    public async Task Hidden_channels_and_tv_or_radio_choices_land_on_the_same_channels_after_a_refresh()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var playlistId = Guid.NewGuid();
        IptvChannel Channel(string id) => new() { PlaylistId = playlistId, ExternalChannelId = id, Name = id, StreamUrl = "http://tv/" + id };

        source.Db.IptvPlaylists.Add(new IptvPlaylist { Id = playlistId, Name = "Freeview" });
        var hidden = Channel("shopping.uk");
        hidden.IsHiddenByAdmin = true;
        var radio = Channel("radio1.uk");
        radio.Kind = IptvChannelKind.Radio;
        radio.KindOverriddenByAdmin = true;
        var notLoadedYet = Channel("new.uk");
        notLoadedYet.IsHiddenByAdmin = true;
        source.Db.IptvChannels.AddRange(hidden, radio, Channel("bbc1.uk"), notLoadedYet);
        await source.Db.SaveChangesAsync(TestContext.Current.CancellationToken);

        target.Db.IptvPlaylists.Add(new IptvPlaylist { Id = playlistId, Name = "Freeview" });
        target.Db.IptvChannels.AddRange(Channel("shopping.uk"), Channel("radio1.uk"), Channel("bbc1.uk"));
        await target.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        target.Db.ChangeTracker.Clear();

        var (_, result) = await BackupTestWorld.CopyAsync(
            new IptvChannelSettingsBackupSection(source.Db),
            new IptvChannelSettingsBackupSection(target.Db));

        var channels = await target.Db.IptvChannels.AsNoTracking().ToDictionaryAsync(c => c.ExternalChannelId, TestContext.Current.CancellationToken);
        channels["shopping.uk"].IsHiddenByAdmin.Should().BeTrue();
        channels["radio1.uk"].Kind.Should().Be(IptvChannelKind.Radio);
        channels["radio1.uk"].KindOverriddenByAdmin.Should().BeTrue();
        channels["bbc1.uk"].IsHiddenByAdmin.Should().BeFalse();
        channels["bbc1.uk"].KindOverriddenByAdmin.Should().BeFalse();
        result.RowsImported.Should().Be(2);
        result.Warnings.Should().Contain(w => w.StartsWith("1 channel setting was skipped because its channel isn't on this server yet."));
    }

    [Fact]
    public async Task Finished_recordings_come_back_when_their_files_are_still_there()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        Directory.CreateDirectory(Recordings);
        var kept = Path.Combine(Recordings, "News_20261001_180000.mp4");
        await File.WriteAllBytesAsync(kept, new byte[16], TestContext.Current.CancellationToken);
        var scheduleId = Guid.NewGuid();
        IptvRecordingSchedule Schedule() => new() { Id = scheduleId, Title = "News", UserId = BackupTestWorld.UserId, ProfileId = Profile, ChannelId = Guid.NewGuid() };
        IptvRecordingSession Session(IptvRecordingSessionStatus status, string? file) => new()
        {
            Title = "News",
            ScheduleId = scheduleId,
            Status = status,
            OutputFilePath = file,
            StartTime = new DateTime(2026, 10, 1, 18, 0, 0, DateTimeKind.Utc),
            EndTime = new DateTime(2026, 10, 1, 18, 30, 0, DateTimeKind.Utc)
        };

        source.Db.IptvRecordingSchedules.Add(Schedule());
        var finished = Session(IptvRecordingSessionStatus.Completed, kept);
        var orphanedSchedule = Session(IptvRecordingSessionStatus.Completed, kept);
        orphanedSchedule.ScheduleId = Guid.NewGuid();
        source.Db.IptvRecordingSessions.AddRange(
            finished,
            orphanedSchedule,
            Session(IptvRecordingSessionStatus.Completed, Path.Combine(Recordings, "Gone_20250101_180000.mp4")),
            Session(IptvRecordingSessionStatus.Pending, null));
        await source.Db.SaveChangesAsync(TestContext.Current.CancellationToken);

        target.Db.IptvRecordingSchedules.Add(Schedule());
        var alreadyHere = Session(IptvRecordingSessionStatus.Completed, Path.Combine(Recordings, "Earlier_20250901_180000.mp4"));
        target.Db.IptvRecordingSessions.Add(alreadyHere);
        await target.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        target.Db.ChangeTracker.Clear();

        var (_, result) = await BackupTestWorld.CopyAsync(DvrSection(source), DvrSection(target));

        (await target.Db.IptvRecordingSessions.Select(s => s.Id).ToListAsync(TestContext.Current.CancellationToken))
            .Should().BeEquivalentTo(new[] { alreadyHere.Id, finished.Id });
        (await target.Db.IptvRecordingSessions.SingleAsync(s => s.Id == finished.Id, TestContext.Current.CancellationToken)).OutputFilePath.Should().Be(kept);
        result.Warnings.Should().Contain(w => w.StartsWith("1 recording was skipped because its file isn't on this server."));
        result.Warnings.Should().Contain(w => w.StartsWith("1 recording was skipped because its recording schedule isn't on this server."));
    }

    [Theory]
    [InlineData("/srv/old-vora/iptv/dvr/News_20261001_180000.ts")]
    [InlineData(@"D:\OldVora\dvr\News_20261001_180000.ts")]
    public async Task A_recording_from_another_server_is_pointed_at_the_file_of_the_same_name_in_this_servers_dvr_folder(string oldPath)
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var copied = await WriteRecordingAsync(Path.Combine(Recordings, "News_20261001_180000.ts"));
        var ids = await AddFinishedRecordingsAsync(source, target, oldPath);

        var (_, result) = await BackupTestWorld.CopyAsync(DvrSection(source), DvrSection(target));

        (await target.Db.IptvRecordingSessions.SingleAsync(s => s.Id == ids[oldPath], TestContext.Current.CancellationToken))
            .OutputFilePath.Should().Be(Path.GetFullPath(copied));
        result.RowsSkipped.Should().Be(0);
    }

    [Fact]
    public async Task A_recording_outside_this_servers_dvr_folder_is_skipped_even_when_its_file_exists()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        Directory.CreateDirectory(Recordings);
        var elsewhere = await WriteRecordingAsync(Path.Combine(_scratch, "elsewhere", "Sport_20261002_180000.ts"));
        var climbsOut = Path.Combine(Recordings, "..", "elsewhere", "Sport_20261002_180000.ts");
        await AddFinishedRecordingsAsync(source, target, elsewhere, climbsOut, typeof(object).Assembly.Location);

        var (_, result) = await BackupTestWorld.CopyAsync(DvrSection(source), DvrSection(target));

        (await target.Db.IptvRecordingSessions.CountAsync(TestContext.Current.CancellationToken)).Should().Be(0);
        result.Warnings.Should().Equal("3 recordings were skipped because their file is outside this server's DVR folder and no file with the same name is in that folder. Copy the recordings into the DVR folder, then restore this section again.");
    }

    [Fact]
    public async Task The_dvr_folder_set_in_server_settings_is_the_one_recordings_must_be_in()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var chosen = Path.Combine(_scratch, "chosen");
        target.Db.ServerSettings.Add(new ServerSetting { DvrStoragePath = chosen });
        await target.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var inChosen = await WriteRecordingAsync(Path.Combine(chosen, "News_20261001_180000.ts"));
        var inDefault = await WriteRecordingAsync(Path.Combine(Recordings, "Sport_20261002_180000.ts"));
        var ids = await AddFinishedRecordingsAsync(source, target, inChosen, inDefault);

        var (_, result) = await BackupTestWorld.CopyAsync(DvrSection(source), DvrSection(target));

        (await target.Db.IptvRecordingSessions.Select(s => s.Id).ToListAsync(TestContext.Current.CancellationToken)).Should().Equal(ids[inChosen]);
        result.Warnings.Should().ContainSingle(w => w.StartsWith("1 recording was skipped because its file is outside this server's DVR folder"));
    }

    [Fact]
    public async Task Images_uploaded_for_a_collection_come_back_with_it_and_provider_images_do_not()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var collection = new Collection { Title = "Favourites", PosterUrl = "/api/artwork/custom/coll_1_poster_a.jpg" };
        source.Db.Collections.Add(collection);
        source.Db.CollectionArtwork.AddRange(
            new CollectionArtwork { CollectionId = collection.Id, Url = "/api/artwork/custom/coll_1_poster_a.jpg", Kind = ArtworkKind.Poster, IsUserUploaded = true, ProviderId = "upload" },
            new CollectionArtwork { CollectionId = collection.Id, Url = "https://image.tmdb.org/t/p/original/x.jpg", Kind = ArtworkKind.Poster, ProviderId = "tmdb" });
        await source.Db.SaveChangesAsync(TestContext.Current.CancellationToken);

        await BackupTestWorld.CopyAsync(
            new CollectionsBackupSection(source.Db, source.References),
            new CollectionsBackupSection(target.Db, target.References));

        (await target.Db.Collections.SingleAsync(TestContext.Current.CancellationToken)).PosterUrl.Should().Be("/api/artwork/custom/coll_1_poster_a.jpg");
        (await target.Db.CollectionArtwork.Select(a => a.Url).ToListAsync(TestContext.Current.CancellationToken))
            .Should().Equal("/api/artwork/custom/coll_1_poster_a.jpg");
    }
}
