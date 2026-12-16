using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public class PostgresDatabaseSizeTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    [Fact]
    public async Task The_size_of_the_current_database_is_read()
    {
        Assert.SkipUnless(PostgresDatabase.IsConfigured, PostgresDatabase.SkipReason);
        await using var db = database.NewContext();

        var bytes = await new DatabaseSizeReader(db).GetSizeBytesAsync(TestContext.Current.CancellationToken);

        bytes.Should().BeGreaterThan(1024 * 1024);
    }
}
