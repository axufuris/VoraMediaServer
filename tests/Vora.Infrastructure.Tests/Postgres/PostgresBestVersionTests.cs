using Microsoft.EntityFrameworkCore;
using Vora.Application.Libraries.ViewModels;
using Vora.Application.Media;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Media;
using Vora.Domain.Enums;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresBestVersionTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task Lists_and_details_give_the_resolution_of_the_best_file()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();
        var library = new MediaLibrary { Name = "Films", Type = LibraryType.Movie };
        db.Add(library);
        string?[][] films = [["1080p", "2160p"], ["4k", "1440p"], ["SD", "720p", null], [null, "1080p"], [null], []];
        for (var i = 0; i < films.Length; i++)
        {
            db.Add(new Movie { Title = $"{i}", LibraryId = library.Id, MediaParts = films[i].Select(r => new MediaPart { FilePath = $"/{Guid.NewGuid()}.mkv", Resolution = r }).ToList() });
        }
        await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        var inLibrary = db.MediaItems.AsNoTracking().Where(m => m.LibraryId == library.Id).OrderBy(m => m.Title);

        var listed = await inLibrary.Select(LibraryItemVM.ProjectionFor(null, db.UserMediaStates, db.UserMediaRatings)).ToListAsync(TestContext.Current.CancellationToken);
        var opened = await inLibrary.Select(MediaDetailsVM.Fields).ToListAsync(TestContext.Current.CancellationToken);

        string?[] expected = ["2160p", "4k", "720p", "1080p", null, null];
        listed.Select(i => i.Resolution).Should().Equal(expected);
        opened.Select(i => i.Resolution).Should().Equal(expected);
    }
}
