using Microsoft.EntityFrameworkCore;
using Vora.Application.Requests;
using Vora.Domain.Entities.Books;
using Vora.Domain.Entities.Library;
using Vora.Domain.Entities.Requests;
using Vora.Domain.Enums;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresRequestedBookTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_requested_book_is_found_by_id_or_title_and_never_in_the_trash()
    {
        await using var db = database.NewContext();
        var library = new MediaLibrary { Name = "Books", Type = LibraryType.Audiobook, FolderPaths = ["/books"] };
        Book Shelved(string title, string? asin = null, string? work = null, DateTime? missing = null) =>
            new() { LibraryId = library.Id, Title = title, SortTitle = title, Authors = "Ada Example", Format = BookFormat.Audiobook, Asin = asin, OpenLibraryWorkId = work, MissingSince = missing };
        var (byTitle, byAsin, byWork, trashed) = (Shelved("The Paper Lighthouse"), Shelved("Other One", asin: "B0ABCDEFGH"), Shelved("Other Two", work: "OL12W"), Shelved("Paper Lighthouse", missing: DateTime.UtcNow));
        db.AddRange(library, byTitle, byAsin, byWork, trashed);
        await db.SaveChangesAsync(Token);
        var books = new RequestedBookRepository(db);

        async Task<Guid?> FindAsync(string id, string title)
        {
            var wanted = RequestedBook.Of(id, title, "Audiobook", new ReadingRequestDetails { Author = "Ada Example" });
            return wanted.FoundIn(await books.FindCandidatesAsync(wanted, Token))?.Id;
        }

        (await FindAsync("hc:1", "The Paper Lighthouse: A Novel")).Should().Be(byTitle.Id);
        (await FindAsync("az:B0ABCDEFGH", "???")).Should().Be(byAsin.Id);
        (await FindAsync("ol:OL12W", "Nothing like it")).Should().Be(byWork.Id);
        (await FindAsync("hc:1", "A Missing Book")).Should().BeNull();
        (await books.GetAsync([byTitle.Id, trashed.Id], Token)).Select(book => book.Id).Should().Equal(byTitle.Id);
    }

    [Fact(Skip = PostgresDatabase.SkipReason, SkipUnless = nameof(PostgresDatabase.IsConfigured), SkipType = typeof(PostgresDatabase))]
    public async Task A_book_server_answers_for_both_formats_and_a_server_for_one_format_comes_first()
    {
        await using var db = database.NewContext();
        db.RequestServers.RemoveRange(await db.RequestServers.ToListAsync(Token));
        RequestServer Server(string name, string type) => new() { Name = name, MediaType = type, ProviderId = "p", Hostname = "h", ApiKey = "k", IsDefault = true, IsEnabled = true };
        db.AddRange(Server("Any book", "Book"), Server("Recordings", "Audiobook"), Server("Films", "Movie"));
        await db.SaveChangesAsync(Token);
        var requests = new RequestRepository(db);

        (await requests.GetServerAsync(null, "EBook"))?.Name.Should().Be("Any book");
        (await requests.GetServerAsync(null, "Audiobook"))?.Name.Should().Be("Recordings");
        (await requests.GetServerAsync(null, "Movie"))?.Name.Should().Be("Films");
        (await requests.GetServerAsync(null, "Comic")).Should().BeNull();
    }
}
