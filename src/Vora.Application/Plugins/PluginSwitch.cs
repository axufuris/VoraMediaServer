using Vora.Application.Settings;

namespace Vora.Application.Plugins;

public static class PluginSwitch
{
    public const string SettingKey = "is_enabled";
    public const string OffValue = "false";

    public static async Task<bool> IsPluginOnAsync(this ISystemSettingsRepository settings, string pluginId) =>
        await settings.GetPluginSettingAsync(pluginId, SettingKey) != OffValue;
}
