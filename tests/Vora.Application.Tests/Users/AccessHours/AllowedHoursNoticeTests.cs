using Vora.Application.Settings;
using Vora.Application.Users;
using Vora.Application.Users.AccessHours;
using Vora.Domain.Entities.Settings;

namespace Vora.Application.Tests.Users.AccessHours;

public class AllowedHoursNoticeTests
{
    private static readonly ProfileWithHours Kid = new(Guid.NewGuid(), "Kid", Guid.NewGuid(), "Parent");

    private readonly IUserRepository _users = Substitute.For<IUserRepository>();
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly AllowedHoursNotice _notice;
    private string? _saved;

    public AllowedHoursNoticeTests()
    {
        _settings.GetSettingsAsync().Returns(new ServerSetting { ScheduleTimeZone = "America/Chicago" });
        _settings.GetPluginSettingAsync(AllowedHoursNotice.SettingGroup, AllowedHoursNotice.SettingKey).Returns(_ => _saved);
        _settings.SetPluginSettingAsync(AllowedHoursNotice.SettingGroup, AllowedHoursNotice.SettingKey, Arg.Do<string>(value => _saved = value)).Returns(Task.CompletedTask);
        _notice = new AllowedHoursNotice(_users, _settings);
    }

    private void Have(params ProfileWithHours[] profiles) => _users.GetProfilesWithHoursAsync().Returns(profiles.ToList());

    [Fact]
    public async Task Old_hours_are_told_until_an_admin_dismisses_it()
    {
        Have(Kid);
        await _notice.DecideAsync();

        (await _notice.GetAsync()).Should().BeEquivalentTo(new { Profiles = new[] { Kid }, TimeZone = "America/Chicago" });

        await _notice.DismissAsync();
        await _notice.DecideAsync();
        (await _notice.GetAsync()).Profiles.Should().BeEmpty();
    }

    [Fact]
    public async Task Hours_set_after_the_update_are_not_told()
    {
        Have();
        await _notice.DecideAsync();
        Have(Kid);
        await _notice.DecideAsync();

        (await _notice.GetAsync()).Profiles.Should().BeEmpty();
    }
}
