using Microsoft.Extensions.Logging.Abstractions;
using Vora.Application.Ai;
using Vora.Application.Notifications;
using Vora.Application.Settings;
using Vora.Domain.Enums;

namespace Vora.Application.Tests.Ai;

public class RetiredAiModelMoverTests
{
    private readonly ISystemSettingsRepository _settings = Substitute.For<ISystemSettingsRepository>();
    private readonly IAdminNotificationManager _notifications = Substitute.For<IAdminNotificationManager>();

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2027, 1, 2, 12, 0, 0, TimeSpan.Zero);
    }

    private Task MoveAsync(params (string Key, string Value)[] saved)
    {
        _settings.GetAllPluginSettingsAsync(AiConnection.PluginId).Returns(StubAiServer.Settings(saved));
        return new RetiredAiModelMover(_settings, _notifications, new Clock(), NullLogger<RetiredAiModelMover>.Instance).MoveAsync();
    }

    [Fact]
    public async Task Saved_models_OpenAI_retires_are_replaced_and_the_admin_is_told_once()
    {
        await MoveAsync(
            (AiConnection.ChatModelKey, "gpt-4o-mini"),
            (AiConnection.CollectionsModelKey, "gpt-5"),
            (AiConnection.PlaylistsModelKey, "gpt-4o-mini"));

        await _settings.Received(1).SetPluginSettingAsync(AiConnection.PluginId, AiConnection.ChatModelKey, "gpt-6-luna");
        await _settings.Received(1).SetPluginSettingAsync(AiConnection.PluginId, AiConnection.CollectionsModelKey, "gpt-6.2-sol");
        await _settings.Received(1).SetPluginSettingAsync(AiConnection.PluginId, AiConnection.PlaylistsModelKey, "gpt-6-luna");
        await _notifications.Received(1).RaiseAsync(
            AdminNotificationSeverity.Info,
            Arg.Any<string>(),
            Arg.Is<string>(m => m.Contains("replacement: gpt-4o-mini is now gpt-6-luna; gpt-5 is now gpt-6.2-sol. The price")),
            Arg.Any<string?>(),
            Arg.Any<bool>());
    }

    [Fact]
    public async Task A_model_that_still_runs_is_kept()
    {
        await MoveAsync((AiConnection.ChatModelKey, "gpt-5.4-mini"), (AiConnection.CollectionsModelKey, "gpt-5.1"), (AiConnection.PlaylistsModelKey, ""));

        await NothingChanged();
    }

    [Fact]
    public async Task Another_server_keeps_its_models()
    {
        await MoveAsync((AiConnection.BaseUrlKey, "https://ai.example.com/v1"), (AiConnection.ChatModelKey, "gpt-4o-mini"));

        await NothingChanged();
    }

    [Fact]
    public async Task A_server_that_saved_nothing_is_left_alone()
    {
        await MoveAsync();

        await NothingChanged();
    }

    private async Task NothingChanged()
    {
        await _settings.DidNotReceiveWithAnyArgs().SetPluginSettingAsync("", "", "");
        _notifications.ReceivedCalls().Should().BeEmpty();
    }
}
