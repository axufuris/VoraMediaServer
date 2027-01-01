using Microsoft.EntityFrameworkCore;
using Vora.Infrastructure.Persistence;

namespace Vora.Infrastructure.Tests;

public class MigrationHistoryTests
{
    public const string Initial = "20260927181700_Initial";
    public const string ChangesSinceInitial = "20261229114303_ChangesSinceInitial";
    public const string AddAudiobooks = "20270101000645_AddAudiobooks";
    public const string AddEbooks = "20270101013953_AddEbooks";
<<<<<<< 9c7ba760
    public const string AddComics = "20270101022820_AddComics";
    public const string AddCatalogDetails = "20270101031600_AddCatalogDetails";
=======
    public const string AddRequestDetails = "20270101024238_AddRequestDetails";
    public const string AddComics = "20270101035450_AddComics";
    public const string AddBooksToWatchlist = "20270101042806_AddBooksToWatchlist";
    public const string AddCatalogDetails = "20270101051123_AddCatalogDetails";
>>>>>>> origin/books-metadata

    [Fact]
    public void The_history_is_initial_then_changes_since_then_plain_migrations()
    {
        using var db = new VoraDbContext(new DbContextOptionsBuilder<VoraDbContext>()
            .UseNpgsql("Host=unused", npgsql => npgsql.UseVector())
            .Options);

<<<<<<< 9c7ba760
        db.Database.GetMigrations().Should().Equal(Initial, ChangesSinceInitial, AddAudiobooks, AddEbooks, AddComics, AddCatalogDetails);
=======
        db.Database.GetMigrations().Should().Equal(Initial, ChangesSinceInitial, AddAudiobooks, AddEbooks, AddRequestDetails, AddComics, AddBooksToWatchlist, AddCatalogDetails);
>>>>>>> origin/books-metadata
    }
}
