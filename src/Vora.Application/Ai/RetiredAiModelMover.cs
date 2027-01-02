using Microsoft.Extensions.Logging;
using Vora.Application.Notifications;
using Vora.Application.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Ai;

public interface IRetiredAiModelMover
{
    Task MoveAsync();
}

// Requests already skip a retired model (AiConnection.ChatModel). This writes
// the same answer into the saved settings, so the AI page shows the model that
// is really used, and tells the admin, since the new one has its own price.
public sealed class RetiredAiModelMover(
    ISystemSettingsRepository settings,
    IAdminNotificationManager notifications,
    TimeProvider clock,
    ILogger<RetiredAiModelMover> logger) : IRetiredAiModelMover
{
    private static readonly string[] ModelKeys =
    {
        AiConnection.ChatModelKey, AiConnection.CollectionsModelKey, AiConnection.PlaylistsModelKey
    };

    public async Task MoveAsync()
    {
        var saved = await settings.GetAllPluginSettingsAsync(AiConnection.PluginId);
        if (!new AiConnection(saved).IsOpenAi) return;

        var today = DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);
        var moves = new List<string>();
        foreach (var key in ModelKeys)
        {
            if (!saved.TryGetValue(key, out var model)) continue;

            var replacement = OpenAiRetiredModels.ReplacementFor(model, today);
            if (replacement == null) continue;

            await settings.SetPluginSettingAsync(AiConnection.PluginId, key, replacement);
            logger.LogInformation("OpenAI is retiring {Model}. {Setting} now uses {Replacement}.", model, key, replacement);
            moves.Add($"{model.Trim()} is now {replacement}");
        }

        if (moves.Count == 0) return;

        await notifications.RaiseAsync(
            AdminNotificationSeverity.Info,
            "Vora changed your AI model",
            $"OpenAI has shut down a model you chose, or is about to, so Vora switched to its replacement: {string.Join("; ", moves.Distinct(StringComparer.OrdinalIgnoreCase))}. The price may differ. You can choose another model under Admin → AI.");
    }
}
