using Vora.Application.Settings;

namespace Vora.Application.Users.AccessHours;

public sealed record ProfileWithHours(Guid ProfileId, string ProfileName, Guid AccountId, string AccountName);

public class AllowedHoursNoticeVM
{
    public List<ProfileWithHours> Profiles { get; set; } = [];
    public string TimeZone { get; set; } = string.Empty;
}

public interface IAllowedHoursNotice
{
    Task DecideAsync();
    Task<AllowedHoursNoticeVM> GetAsync();
    Task DismissAsync();
}

// Hours saved before the server checked them start to count with the update. Admins are told once, and only on a
// server that had such hours at the first start that checks them: whoever sets hours later knows that they count.
public class AllowedHoursNotice(IUserRepository users, ISystemSettingsRepository settings) : IAllowedHoursNotice
{
    public const string SettingGroup = "vora_notices";
    public const string SettingKey = "allowed_hours_count";
    public const string Waiting = "waiting";
    public const string Done = "done";

    public async Task DecideAsync()
    {
        if (await settings.GetPluginSettingAsync(SettingGroup, SettingKey) != null) return;
        var profiles = await users.GetProfilesWithHoursAsync();
        await settings.SetPluginSettingAsync(SettingGroup, SettingKey, profiles.Count > 0 ? Waiting : Done);
    }

    public async Task<AllowedHoursNoticeVM> GetAsync()
    {
        if (await settings.GetPluginSettingAsync(SettingGroup, SettingKey) != Waiting) return new AllowedHoursNoticeVM();
        return new AllowedHoursNoticeVM
        {
            Profiles = await users.GetProfilesWithHoursAsync(),
            TimeZone = ScheduleClock.Resolve((await settings.GetSettingsAsync()).ScheduleTimeZone).Id
        };
    }

    public Task DismissAsync() => settings.SetPluginSettingAsync(SettingGroup, SettingKey, Done);
}
