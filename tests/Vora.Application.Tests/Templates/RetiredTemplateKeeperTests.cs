using Vora.Application.Settings;
using Vora.Application.Templates;
using Vora.Application.Users;
using Vora.Domain.Entities.Settings;
using Vora.Domain.Entities.Templates;

namespace Vora.Application.Tests.Templates;

public sealed class RetiredTemplateKeeperTests
{
    [Theory]
    [InlineData("vora-noir", "vora-cinema", "vora-cinema", "vora-noir")]
    [InlineData("vora-aurora", "vora-noir", "vora-cinema", "vora-noir")]
    [InlineData("vora-aurora", "vora-cinema", "vora-velvet", "vora-velvet")]
    [InlineData("vora-aurora", "vora-cinema", "snow-day", null)]
    public async Task Keeps_only_what_a_profile_the_default_or_a_schedule_uses(string chosen, string byDefault, string scheduled, string? kept)
    {
        var editor = Substitute.For<IClientTemplateEditor>();
        var users = Substitute.For<IUserRepository>();
        users.GetChosenClientTemplateIdsAsync().Returns([chosen]);
        var schedules = Substitute.For<IClientTemplateScheduleRepository>();
        schedules.GetAllAsync().Returns([new ClientTemplateSchedule { TemplateId = scheduled, Name = "Winter" }]);
        var settings = Substitute.For<ISystemSettingsRepository>();
        settings.GetSettingsAsync().Returns(new ServerSetting { DefaultClientTemplateId = byDefault });

        await new RetiredTemplateKeeper(editor, users, schedules, settings).KeepInUseAsync();

        editor.ReceivedCalls().Select(call => call.GetArguments()[0]).Should().Equal(kept == null ? [] : [kept]);
    }
}
