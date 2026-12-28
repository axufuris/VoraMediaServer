using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresMissingResolutionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Stored_files_get_the_resolution_measured_from_their_video()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);

        var library = new MediaLibrary { Name = "Movies", Type = LibraryType.Movie, FolderPaths = ["/movies"] };
        var movie = new Movie { Title = "Soulm8te", LibraryId = library.Id, LastOverlayGeneratedAt = DateTime.UtcNow };
        movie.MediaParts.Add(new MediaPart { FilePath = "/movies/Soulm8te 1080p.mp4", Resolution = "1080p", VideoTracks = [new MediaVideoTrack { Codec = "h264", Width = 1920, Height = 1080 }] });
        movie.MediaParts.Add(new MediaPart { FilePath = "/movies/Soulm8te (2026).mp4", Edition = "IMAX", VideoTracks = [new MediaVideoTrack { Codec = "hevc", Width = 3840, Height = 1600 }] });
        await using (var seed = database.NewContext())
        {
            seed.AddRange(library, movie);
            await seed.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        await using (var db = database.NewContext())
        {
            var filledIn = await new MediaRepository(NullLogger<MediaRepository>.Instance, db).FillInMissingResolutionsAsync();
            filledIn.Labelled.Values.Should().Equal("2160p");
            filledIn.LibrariesToRedraw.Should().Equal(library.Id);
        }

        await using var check = database.NewContext();
        var stored = await check.MediaItems.AsNoTracking().Include(m => m.MediaParts).SingleAsync(m => m.Id == movie.Id, TestContext.Current.CancellationToken);
        stored.MediaParts.Select(p => p.Resolution).Should().BeEquivalentTo("1080p", "2160p");
        stored.LastOverlayGeneratedAt.Should().BeNull();
        stored.Edition.Should().Be("IMAX");
    }
}
