using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Media;
using Vora.Infrastructure.Persistence;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests;

public class ItemOwningFileTests
{
    private const string Path = "/media/movies/Runner (2026)/Runner (2026).mkv";

    private readonly VoraDbContext _db = new(new DbContextOptionsBuilder<VoraDbContext>()
        .UseInMemoryDatabase("item-owning-file-tests-" + Guid.NewGuid().ToString("N"))
        .Options);

    private Movie AddMovie(Guid libraryId, string filePath, DateTime? missingSince = null)
    {
        var movie = new Movie { Id = Guid.NewGuid(), Title = "Runner", LibraryId = libraryId, MissingSince = missingSince };
        movie.MediaParts.Add(new MediaPart { Id = Guid.NewGuid(), FilePath = filePath, MediaItemId = movie.Id });
        _db.Set<Movie>().Add(movie);
        return movie;
    }

    private Task<Guid?> OwnerAsync(Guid libraryId, string filePath) =>
        new MediaRepository(NullLogger<MediaRepository>.Instance, _db).GetItemOwningFileAsync(libraryId, filePath);

    [Fact]
    public async Task The_item_whose_part_is_the_file_owns_it()
    {
        var libraryId = Guid.NewGuid();
        var movie = AddMovie(libraryId, Path);
        AddMovie(libraryId, "/media/movies/Other (2025)/Other (2025).mkv");
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await OwnerAsync(libraryId, Path)).Should().Be(movie.Id);
    }

    [Fact]
    public async Task A_file_in_another_library_or_in_the_trash_has_no_owner()
    {
        var libraryId = Guid.NewGuid();
        AddMovie(Guid.NewGuid(), Path);
        AddMovie(libraryId, Path, missingSince: DateTime.UtcNow);
        await _db.SaveChangesAsync(TestContext.Current.CancellationToken);

        (await OwnerAsync(libraryId, Path)).Should().BeNull();
    }
}
