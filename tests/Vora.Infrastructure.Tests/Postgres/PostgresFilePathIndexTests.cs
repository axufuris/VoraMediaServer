using Microsoft.EntityFrameworkCore;
using Vora.Domain.Entities.Media;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresFilePathIndexTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_longest_path_in_a_script_of_three_bytes_a_letter_is_saved_and_found()
    {
        var random = new Random(7);
        var path = new string(Enumerable.Range(0, 1024).Select(_ => (char)random.Next(0x4E00, 0x9FA5)).ToArray());
        await using var db = database.NewContext();
        db.MediaParts.Add(new MediaPart { FilePath = path });

        await db.SaveChangesAsync(Token);

        (await db.MediaParts.CountAsync(p => p.FilePath == path, Token)).Should().Be(1);
    }

    [Theory]
    [InlineData("= 'a'")]
    [InlineData("= ANY (ARRAY['a', 'b']::text[])")]
    public async Task A_file_is_looked_up_through_the_index(string condition)
    {
        await using var db = database.NewContext();
        await using var transaction = await db.Database.BeginTransactionAsync(Token);
        await db.Database.ExecuteSqlRawAsync("SET LOCAL enable_seqscan = off", Token);

        var plan = await db.Database.SqlQueryRaw<string>("EXPLAIN SELECT \"Id\" FROM \"MediaParts\" WHERE \"FilePath\" " + condition).ToListAsync(Token);

        plan.Should().Contain(line => line.Contains("IX_MediaParts_FilePath"));
    }
}
