using System.Globalization;
using Vora.Application.Settings;

namespace Vora.Application.Books.Scanning;

public sealed record ReadingRules(string Files, int Version)
{
    public static readonly ReadingRules Comics = new("comics", 1);
    public static readonly ReadingRules Matches = new("matches", 1);
    public static readonly ReadingRules Books = new("books", 3);
    public static readonly ReadingRules Pictures = new("pictures", 1);
}

public interface IReadingRulesHistory
{
    Task<DateTime> InUseSinceAsync(ReadingRules rules);
}

public sealed class ReadingRulesHistory(ISystemSettingsRepository settings, TimeProvider clock) : IReadingRulesHistory
{
    public const string SettingsOwner = "vora_reading_rules";

    public async Task<DateTime> InUseSinceAsync(ReadingRules rules)
    {
        var kept = (await settings.GetPluginSettingAsync(SettingsOwner, rules.Files))?.Split('|');
        if (kept is [var version, var since]
            && version == rules.Version.ToString(CultureInfo.InvariantCulture)
            && DateTime.TryParse(since, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var moment)) return moment.ToUniversalTime();

        var now = clock.GetUtcNow().UtcDateTime;
        await settings.SetPluginSettingAsync(SettingsOwner, rules.Files, string.Create(CultureInfo.InvariantCulture, $"{rules.Version}|{now:O}"));
        return now;
    }
}
