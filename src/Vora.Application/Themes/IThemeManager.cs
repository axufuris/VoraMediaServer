using Vora.Application.Analysis;
using Vora.Application.Settings;

namespace Vora.Application.Themes;

public interface IThemeManager
{
    Task<ActiveThemeVM> GetActiveAsync();
    Task<bool> SetActiveIdAsync(string themeId);
}

public class ThemeManager(IThemeRegistry registry, ISystemSettingsRepository settingsRepository, IClientNotifier notifier) : IThemeManager
{
    public async Task<ActiveThemeVM> GetActiveAsync()
    {
        var settings = await settingsRepository.GetSettingsAsync();
        var theme = registry.Get(settings.AdminThemeId);
        return new ActiveThemeVM(theme?.Id ?? BuiltInThemes.Fallback, theme?.Revision);
    }

    public async Task<bool> SetActiveIdAsync(string themeId)
    {
        if (string.IsNullOrWhiteSpace(themeId) || !registry.Exists(themeId)) return false;

        var settings = await settingsRepository.GetSettingsForUpdateAsync();
        settings.AdminThemeId = themeId;
        await settingsRepository.SaveChangesAsync();
        await notifier.NotifyAdminThemeChangedAsync(themeId);
        return true;
    }
}
