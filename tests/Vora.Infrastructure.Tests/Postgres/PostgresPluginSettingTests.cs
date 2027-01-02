using Microsoft.EntityFrameworkCore;
using Vora.Infrastructure.Persistence.Repositories;

namespace Vora.Infrastructure.Tests.Postgres;

public sealed class PostgresPluginSettingTests(PostgresDatabase database) : IClassFixture<PostgresDatabase>
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_setting_saved_for_the_first_time_by_several_tasks_at_once_is_kept_once()
    {
        var owner = "made_up_" + Guid.NewGuid().ToString("N")[..8];

        for (var round = 0; round < 10; round++)
        {
            var key = $"key-{round}";
            await Task.WhenAll(Enumerable.Range(0, 6).Select(writer => Task.Run(() => SaveAsync(owner, key, $"value-{writer}"), Token)));
        }

        await using var db = database.NewContext();
        var saved = await db.PluginSettings.Where(s => s.PluginId == owner).ToListAsync(Token);
        Assert.Equal(10, saved.Count);
        Assert.All(saved, setting => Assert.StartsWith("value-", setting.Value));
    }

    private async Task SaveAsync(string owner, string key, string value)
    {
        await using var db = database.NewContext();
        await new SystemSettingsRepository(db).SetPluginSettingAsync(owner, key, value);
    }
}
