using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Vora.Application.Metadata;
using Vora.Application.Settings;
using Vora.Application.Subtitles;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Backups.Sections;

namespace Vora.Infrastructure.Tests.Backups;

public sealed class MediaEditsRestoreTests : IDisposable
{
    private const string MatrixFile = "/media/Movies/The Matrix (1999)/The Matrix (1999).mkv";
    private const string PilotFile = "/media/TV Shows/Breaking Bad/Season 01/Breaking Bad - S01E02.mkv";
    private const string TrackFile = "/media/Music/Radiohead/OK Computer/02 - Paranoid Android.flac";
    private readonly string _scratch = Path.Combine(Path.GetTempPath(), "vora-subs-" + Guid.NewGuid().ToString("N"));

    private string Subtitles => Path.Combine(_scratch, "subtitles");

    public void Dispose()
    {
        if (Directory.Exists(_scratch)) Directory.Delete(_scratch, recursive: true);
    }

    private MediaEditsBackupSection Section(BackupTestWorld world) =>
        new(world.Db, world.References, Options.Create(new StoragePathsOptions { Subtitles = Subtitles }));

    private static async Task<string> WriteSubtitleAsync(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        await File.WriteAllTextAsync(path, "WEBVTT", TestContext.Current.CancellationToken);
        return path;
    }

    private static async Task AddDownloadedSubtitleAsync(BackupTestWorld world, string externalFilePath)
    {
        var part = await world.Db.MediaParts.SingleAsync(p => p.FilePath == MatrixFile, TestContext.Current.CancellationToken);
        world.Db.MediaSubtitleTracks.Add(new MediaSubtitleTrack { MediaPartId = part.Id, ExternalFilePath = externalFilePath, IsDownloaded = true, Language = "English", Codec = "webvtt" });
        await world.Db.SaveChangesAsync(TestContext.Current.CancellationToken);
    }

    private static void AddFiles(BackupTestWorld world)
    {
        world.Db.MediaParts.AddRange(
            new MediaPart { FilePath = MatrixFile, MediaItemId = world.Matrix },
            new MediaPart { FilePath = PilotFile, MediaItemId = world.Pilot },
            new MediaPart { FilePath = TrackFile, MediaItemId = world.ParanoidAndroid });
        world.Db.SaveChanges();
        world.Db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Hand_made_changes_follow_their_files_to_a_rebuilt_server()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        AddFiles(source);
        AddFiles(target);
        var ct = TestContext.Current.CancellationToken;
        var subtitleFile = await WriteSubtitleAsync(SubtitleStorePath.TrackFile(new StoragePathsOptions { Subtitles = Subtitles }, source.Matrix, Guid.NewGuid()));

        var matrix = await source.Db.MediaItems.SingleAsync(m => m.Id == source.Matrix, ct);
        matrix.Title = "The Matrix (Director's Cut)";
        matrix.Overview = "Edited by hand.";
        matrix.TmdbId = "604";
        matrix.LockedFields = new List<string> { nameof(MediaItem.Title), nameof(MediaItem.Overview), MediaEditsBackupSection.MarkersLock, MediaMatchManager.MatchLock };
        var pilot = await source.Db.Set<Episode>().SingleAsync(e => e.Id == source.Pilot, ct);
        var season = await source.Db.Set<Season>().SingleAsync(s => s.Id == pilot.SeasonId, ct);
        season.Title = "The First Season";
        season.LockedFields = new List<string> { nameof(Season.Title) };
        var show = await source.Db.Set<TvShow>().SingleAsync(s => s.Id == season.TvShowId, ct);
        show.Overview = "A chemistry teacher.";
        show.LockedFields = new List<string> { nameof(TvShow.Overview) };
        var album = await source.Db.Albums.SingleAsync(a => a.Id == source.OkComputer, ct);
        album.Title = "OK Computer OKNOTOK";
        album.LockedFields = new List<string> { nameof(Album.Title) };
        var artist = await source.Db.Artists.SingleAsync(a => a.Id == source.Radiohead, ct);
        artist.Biography = "From Abingdon.";
        artist.LockedFields = new List<string> { nameof(Artist.Biography) };
        var gone = await source.Db.MediaItems.SingleAsync(m => m.Id == source.OnlyOnSource, ct);
        gone.LockedFields = new List<string> { nameof(MediaItem.Title) };
        source.Db.MediaItemMarkers.AddRange(
            new MediaItemMarker { MediaItemId = source.Matrix, Type = MarkerType.Intro, Start = TimeSpan.FromSeconds(10), End = TimeSpan.FromSeconds(70) },
            new MediaItemMarker { MediaItemId = source.Matrix, Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(128), End = TimeSpan.FromMinutes(136) });
        source.Db.MediaArtwork.Add(new MediaArtwork { MediaItemId = source.Matrix, Url = "/api/artwork/custom/media_matrix_poster.jpg", Kind = ArtworkKind.Poster, IsUserUploaded = true, ProviderId = "upload" });
        var sourcePart = await source.Db.MediaParts.SingleAsync(p => p.FilePath == MatrixFile, ct);
        source.Db.MediaSubtitleTracks.Add(new MediaSubtitleTrack { MediaPartId = sourcePart.Id, ExternalFilePath = subtitleFile, IsDownloaded = true, Language = "English", Codec = "webvtt" });
        await source.Db.SaveChangesAsync(ct);

        target.Db.MediaItemMarkers.Add(new MediaItemMarker { MediaItemId = target.Matrix, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(5) });
        var wrongMatch = await target.Db.MediaItems.SingleAsync(m => m.Id == target.Matrix, ct);
        wrongMatch.TmdbId = "999999";
        await target.Db.SaveChangesAsync(ct);
        target.Db.ChangeTracker.Clear();

        var (_, result) = await BackupTestWorld.CopyAsync(Section(source), Section(target));

        var restored = await target.Db.MediaItems.AsNoTracking().SingleAsync(m => m.Id == target.Matrix, ct);
        restored.Title.Should().Be("The Matrix (Director's Cut)");
        restored.Overview.Should().Be("Edited by hand.");
        restored.TmdbId.Should().Be("604");
        restored.LockedFields.Should().Contain(new[] { nameof(MediaItem.Title), MediaEditsBackupSection.MarkersLock, MediaMatchManager.MatchLock });
        (await target.Db.MediaItemMarkers.Where(k => k.MediaItemId == target.Matrix).Select(k => k.Type).ToListAsync(ct))
            .Should().BeEquivalentTo(new[] { MarkerType.Intro, MarkerType.Credits });
        (await target.Db.MediaArtwork.Where(a => a.MediaItemId == target.Matrix).Select(a => a.Url).ToListAsync(ct))
            .Should().Equal("/api/artwork/custom/media_matrix_poster.jpg");
        var targetPart = await target.Db.MediaParts.SingleAsync(p => p.FilePath == MatrixFile, ct);
        (await target.Db.MediaSubtitleTracks.SingleAsync(t => t.MediaPartId == targetPart.Id, ct)).ExternalFilePath.Should().Be(subtitleFile);

        var targetPilot = await target.Db.Set<Episode>().AsNoTracking().SingleAsync(e => e.Id == target.Pilot, ct);
        var targetSeason = await target.Db.Set<Season>().AsNoTracking().SingleAsync(s => s.Id == targetPilot.SeasonId, ct);
        targetSeason.Title.Should().Be("The First Season");
        (await target.Db.Set<TvShow>().AsNoTracking().SingleAsync(s => s.Id == targetSeason.TvShowId, ct)).Overview.Should().Be("A chemistry teacher.");
        (await target.Db.Albums.AsNoTracking().SingleAsync(a => a.Id == target.OkComputer, ct)).Title.Should().Be("OK Computer OKNOTOK");
        (await target.Db.Artists.AsNoTracking().SingleAsync(a => a.Id == target.Radiohead, ct)).Biography.Should().Be("From Abingdon.");

        result.Warnings.Should().Contain(w => w.StartsWith("1 edited title was skipped because its item isn't on this server."));
        result.Warnings.Should().Contain(w => w.StartsWith("1 title was matched again by hand."));
    }

    [Fact]
    public async Task A_hand_edited_marker_on_an_unlocked_title_replaces_only_its_own_kind()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        AddFiles(source);
        AddFiles(target);
        var ct = TestContext.Current.CancellationToken;
        source.Db.MediaItemMarkers.AddRange(
            new MediaItemMarker { MediaItemId = source.Pilot, Type = MarkerType.Intro, Start = TimeSpan.FromSeconds(12), End = TimeSpan.FromSeconds(52), Origin = MarkerOrigin.Manual },
            new MediaItemMarker { MediaItemId = source.Pilot, Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(45), End = TimeSpan.FromMinutes(47) });
        await source.Db.SaveChangesAsync(ct);
        target.Db.MediaItemMarkers.AddRange(
            new MediaItemMarker { MediaItemId = target.Pilot, Type = MarkerType.Intro, Start = TimeSpan.Zero, End = TimeSpan.FromSeconds(30) },
            new MediaItemMarker { MediaItemId = target.Pilot, Type = MarkerType.Credits, Start = TimeSpan.FromMinutes(44), End = TimeSpan.FromMinutes(47) });
        await target.Db.SaveChangesAsync(ct);
        target.Db.ChangeTracker.Clear();

        await BackupTestWorld.CopyAsync(Section(source), Section(target));

        var markers = await target.Db.MediaItemMarkers.AsNoTracking().Where(k => k.MediaItemId == target.Pilot).ToListAsync(ct);
        markers.Should().HaveCount(2);
        markers.Single(k => k.Type == MarkerType.Intro).Should().Match<MediaItemMarker>(k => k.Origin == MarkerOrigin.Manual && k.Start == TimeSpan.FromSeconds(12));
        markers.Single(k => k.Type == MarkerType.Credits).Start.Should().Be(TimeSpan.FromMinutes(44));
        (await target.Db.MediaItems.AsNoTracking().SingleAsync(m => m.Id == target.Pilot, ct)).LockedFields.Should().BeEmpty();
    }

    [Fact]
    public async Task A_locked_local_poster_points_at_the_title_it_was_restored_onto()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        AddFiles(source);
        AddFiles(target);
        var ct = TestContext.Current.CancellationToken;
        var matrix = await source.Db.MediaItems.SingleAsync(m => m.Id == source.Matrix, ct);
        matrix.PosterUrl = $"/api/artwork/local/{source.Matrix}/poster.jpg?v=638000000000000000";
        matrix.LockedFields = new List<string> { nameof(MediaItem.PosterUrl) };
        await source.Db.SaveChangesAsync(ct);

        await BackupTestWorld.CopyAsync(Section(source), Section(target));

        target.Matrix.Should().NotBe(source.Matrix);
        (await target.Db.MediaItems.AsNoTracking().SingleAsync(m => m.Id == target.Matrix, ct)).PosterUrl
            .Should().Be($"/api/artwork/local/{target.Matrix}/poster.jpg?v=638000000000000000");
    }

    [Fact]
    public async Task A_downloaded_subtitle_whose_file_is_gone_is_skipped()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        AddFiles(source);
        AddFiles(target);
        var ct = TestContext.Current.CancellationToken;
        await AddDownloadedSubtitleAsync(source, SubtitleStorePath.TrackFile(new StoragePathsOptions { Subtitles = Subtitles }, source.Matrix, Guid.NewGuid()));

        var (_, result) = await BackupTestWorld.CopyAsync(Section(source), Section(target));

        (await target.Db.MediaSubtitleTracks.CountAsync(ct)).Should().Be(0);
        result.Warnings.Should().Contain(w => w.StartsWith("1 downloaded subtitle was skipped because its file isn't on this server."));
    }

    [Theory]
    [InlineData('/', "/srv/old-vora/data/subtitles")]
    [InlineData('\\', @"D:\OldVora\subtitles")]
    public async Task A_downloaded_subtitle_from_another_server_is_found_in_this_servers_subtitle_folder(char separator, string oldRoot)
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        AddFiles(source);
        AddFiles(target);
        var ct = TestContext.Current.CancellationToken;
        var trackId = Guid.NewGuid();
        var layout = Path.GetRelativePath(Subtitles, SubtitleStorePath.TrackFile(new StoragePathsOptions { Subtitles = Subtitles }, source.Matrix, trackId));
        var copied = await WriteSubtitleAsync(Path.Combine(Subtitles, layout));
        await AddDownloadedSubtitleAsync(source, oldRoot + separator + layout.Replace(Path.DirectorySeparatorChar, separator));

        var (_, result) = await BackupTestWorld.CopyAsync(Section(source), Section(target));

        var targetPart = await target.Db.MediaParts.SingleAsync(p => p.FilePath == MatrixFile, ct);
        (await target.Db.MediaSubtitleTracks.SingleAsync(t => t.MediaPartId == targetPart.Id, ct)).ExternalFilePath.Should().Be(Path.GetFullPath(copied));
        result.RowsSkipped.Should().Be(0);
    }

    [Fact]
    public async Task A_downloaded_subtitle_outside_this_servers_subtitle_folder_is_never_attached()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        AddFiles(source);
        AddFiles(target);
        var ct = TestContext.Current.CancellationToken;
        var elsewhere = Path.Combine(_scratch, "elsewhere");
        var systemFile = await WriteSubtitleAsync(Path.Combine(elsewhere, "passwd"));
        var shapedLikeTheStore = await WriteSubtitleAsync(SubtitleStorePath.TrackFile(new StoragePathsOptions { Subtitles = elsewhere }, source.Matrix, Guid.NewGuid()));
        var climbsOut = Path.Combine(Subtitles, "..", "elsewhere", "passwd");
        await AddDownloadedSubtitleAsync(source, systemFile);
        await AddDownloadedSubtitleAsync(source, shapedLikeTheStore);
        await AddDownloadedSubtitleAsync(source, climbsOut);
        await AddDownloadedSubtitleAsync(source, typeof(object).Assembly.Location);

        var (_, result) = await BackupTestWorld.CopyAsync(Section(source), Section(target));

        (await target.Db.MediaSubtitleTracks.CountAsync(ct)).Should().Be(0);
        result.Warnings.Should().Contain(w => w.StartsWith("4 downloaded subtitles were skipped because their file isn't on this server."));
    }

    [Fact]
    public async Task Libraries_are_added_or_updated_by_name_and_others_are_left_alone()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var ct = TestContext.Current.CancellationToken;
        var movies = await source.Db.MediaLibraries.SingleAsync(l => l.Id == source.MoviesLibrary, ct);
        movies.ExcludeFilters = new List<string> { ".TDARR" };
        movies.EnableCreditsDetection = true;
        var anime = new MediaLibrary { Name = "Anime", Type = LibraryType.TvShow, FolderPaths = new List<string> { "/media/Anime" }, EnableIntroDetection = false };
        source.Db.MediaLibraries.Add(anime);
        await source.Db.SaveChangesAsync(ct);
        target.Db.MediaLibraries.Add(new MediaLibrary { Name = "Home Videos", Type = LibraryType.Movie, FolderPaths = new List<string> { "/media/Home" } });
        await target.Db.SaveChangesAsync(ct);
        target.Db.ChangeTracker.Clear();

        var (_, result) = await BackupTestWorld.CopyAsync(
            new LibraryDefinitionsBackupSection(source.Db),
            new LibraryDefinitionsBackupSection(target.Db));

        var libraries = await target.Db.MediaLibraries.AsNoTracking().ToListAsync(ct);
        libraries.Select(l => l.Name).Should().BeEquivalentTo(new[] { "Movies", "TV Shows", "Music", "Anime", "Home Videos" });
        var targetMovies = libraries.Single(l => l.Name == "Movies");
        targetMovies.Id.Should().Be(target.MoviesLibrary);
        targetMovies.ExcludeFilters.Should().Equal(".TDARR");
        targetMovies.EnableCreditsDetection.Should().BeTrue();
        var targetAnime = libraries.Single(l => l.Name == "Anime");
        targetAnime.Id.Should().Be(anime.Id);
        targetAnime.EnableIntroDetection.Should().BeFalse();
        result.Warnings[0].Should().Be("Added the library Anime. Scan it to bring its titles in, then restore the user-data sections again.");
    }

    [Fact]
    public async Task A_library_whose_folders_this_server_cannot_see_is_restored_as_it_was_with_a_warning()
    {
        using var source = BackupTestWorld.Source();
        using var target = BackupTestWorld.RebuiltTarget();
        var ct = TestContext.Current.CancellationToken;
        var mounted = Directory.CreateDirectory(Path.Combine(_scratch, "movies")).FullName;
        var movies = await source.Db.MediaLibraries.SingleAsync(l => l.Id == source.MoviesLibrary, ct);
        movies.FolderPaths = new List<string> { mounted };
        var music = await source.Db.MediaLibraries.SingleAsync(l => l.Id == source.MusicLibrary, ct);
        music.FolderPaths = new List<string> { "/media/Music", mounted, "/mnt/music2" };
        await source.Db.SaveChangesAsync(ct);

        var (_, result) = await BackupTestWorld.CopyAsync(new LibraryDefinitionsBackupSection(source.Db), new LibraryDefinitionsBackupSection(target.Db));

        (await target.Db.MediaLibraries.AsNoTracking().SingleAsync(l => l.Name == "TV Shows", ct)).FolderPaths.Should().Equal("/media/TV Shows");
        (await target.Db.MediaLibraries.AsNoTracking().SingleAsync(l => l.Name == "Music", ct)).FolderPaths.Should().Equal("/media/Music", mounted, "/mnt/music2");
        result.Warnings.Should().BeEquivalentTo(
            "The library TV Shows points at /media/TV Shows, which this server can't see. Check that the folder is mounted, or edit the library.",
            "The library Music points at /media/Music and /mnt/music2, which this server can't see. Check that the folders are mounted, or edit the library.");
    }
}
