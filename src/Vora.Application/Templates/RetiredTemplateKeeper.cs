using Vora.Application.Settings;
using Vora.Application.Users;

namespace Vora.Application.Templates;

public interface IRetiredTemplateKeeper
{
    Task KeepInUseAsync();
}

/// <summary>Turns a template that is no longer built in into the server's own where a profile, a schedule or the default uses it, so nobody's look changes.</summary>
public sealed class RetiredTemplateKeeper(
    IClientTemplateEditor editor,
    IUserRepository users,
    IClientTemplateScheduleRepository schedules,
    ISystemSettingsRepository settings) : IRetiredTemplateKeeper
{
    public async Task KeepInUseAsync()
    {
        var used = (await users.GetChosenClientTemplateIdsAsync())
            .Concat((await schedules.GetAllAsync()).Select(schedule => schedule.TemplateId))
            .Append((await settings.GetSettingsAsync()).DefaultClientTemplateId)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var id in BuiltInTemplates.RetiredIds.Where(used.Contains)) await editor.KeepRetiredAsync(id);
    }
}
