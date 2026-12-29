using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Vora.Application.Analysis;
using Vora.Application.Libraries;
using Vora.Application.Media;
using Vora.Application.Metadata;
using Vora.Application.Notifications;
using Vora.Application.Posters;
using Vora.Application.Requests;
using Vora.Application.Settings;
using Vora.Application.Tasks;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;
using Vora.Plugins.Interfaces;
using Vora.Plugins.Providers.Local;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresMovieExtraOwnerTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>, IDisposable
{
    private readonly string _root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "vora-extra-owner-" + Guid.NewGuid().ToString("N")));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    private string Write(params string[] parts)
    {
        var path = Path.Combine(_root, Path.Combine(parts));
        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? _root);
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private static Movie Film(string title, int year, string filePath)
    {
        var movie = new Movie { Title = title, ReleaseDate = new DateOnly(year, 2, 8) };
        movie.MediaParts.Add(new MediaPart { FilePath = filePath, MediaItemId = movie.Id });
        return movie;
    }

    private async Task<Guid> SeedAsync(params Movie[] films)
    {
        var library = new MediaLibrary { Name = "Movies " + Guid.NewGuid().ToString("N")[..8], Type = LibraryType.Movie, FolderPaths = [_root] };
        foreach (var film in films) film.LibraryId = library.Id;
        await using var db = database.NewContext();
        db.Add(library);
        db.AddRange(films);
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        return library.Id;
    }

    private async Task ScanAsync(Guid libraryId, string filePath)
    {
        await using var db = database.NewContext();
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { ScanIgnoredFolders = [] });
        var ingestion = new MediaIngestionService(
            new MediaRepository(NullLogger<MediaRepository>.Instance, db),
            new LibraryRepository(db, Substitute.For<IOverlaySweepService>()),
            Substitute.For<IRequestManager>(),
            Substitute.For<IMusicRepository>(),
            Substitute.For<ITaskQueueManager>(),
            Substitute.For<IMediaAnalyzerService>(),
            new ReferenceWriteGate(),
            settings,
            Substitute.For<IAdminNotificationManager>(),
            Options.Create(new StoragePathsOptions { CustomArtwork = Path.Combine(_root, ".artwork") }),
            Substitute.For<Vora.Application.Posters.ISeriesMultiAudioCanvases>(),
            NullLogger<MediaIngestionService>.Instance);
        var scanner = new VoraLocalMediaScannerProvider(NullLogger<VoraLocalMediaScannerProvider>.Instance, ingestion, new NullTaskProgressReporter());

        await scanner.ScanMovieFileAsync(libraryId, filePath);
    }

    private async Task<Guid?> OwnerOfExtraAsync(string filePath)
    {
        await using var db = database.NewContext();
        return await db.Set<MediaExtra>().AsNoTracking()
            .Where(extra => extra.Parts.Any(part => part.FilePath == filePath))
            .Select(extra => (Guid?)extra.MediaItemId)
            .SingleOrDefaultAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_trailer_joins_the_film_in_its_folder_when_the_films_stored_year_is_not_the_folders()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var movie = Film("Would You Rather", 2013, Write("Would You Rather (2012)", "Would You Rather (2012).mkv"));
        var trailer = Write("Would You Rather (2012)", "Would You Rather (2012)-trailer.mp4");
        var libraryId = await SeedAsync(movie);

        await ScanAsync(libraryId, trailer);

        (await OwnerOfExtraAsync(trailer)).Should().Be(movie.Id);
    }

    [Fact]
    public async Task A_file_in_a_trailers_folder_joins_the_film_in_the_movie_folder_above_it()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var movie = Film("Would You Rather", 2013, Write("Would You Rather (2012)", "Would You Rather (2012).mkv"));
        var teaser = Write("Would You Rather (2012)", "Trailers", "Teaser.mp4");
        var libraryId = await SeedAsync(movie);

        await ScanAsync(libraryId, teaser);

        (await OwnerOfExtraAsync(teaser)).Should().Be(movie.Id);
    }

    [Fact]
    public async Task A_trailer_in_a_folder_of_several_films_goes_by_title_and_year_never_to_the_first_film()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var collateral = Film("Collateral", 2004, Write("Heat (1995)", "Collateral (2004).mkv"));
        var heat = Film("Heat", 1995, Write("Heat (1995)", "Heat (1995).mkv"));
        var trailer = Write("Heat (1995)", "Heat (1995)-trailer.mkv");
        var libraryId = await SeedAsync(collateral, heat);

        await ScanAsync(libraryId, trailer);

        (await OwnerOfExtraAsync(trailer)).Should().Be(heat.Id);
    }

    [Fact]
    public async Task A_trailer_in_a_folder_of_several_films_is_never_given_to_one_of_them_by_guess()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        var collateral = Film("Collateral", 2004, Write("Thrillers", "Collateral (2004).mkv"));
        var heat = Film("Heat", 1995, Write("Thrillers", "Heat (1995).mkv"));
        var trailer = Write("Thrillers", "Teaser-trailer.mkv");
        var libraryId = await SeedAsync(collateral, heat);

        await ScanAsync(libraryId, trailer);

        (await OwnerOfExtraAsync(trailer)).Should().BeNull();
    }
}
