using Vora.Application.Analysis;
using Vora.Application.Integrations;
using Vora.Domain.Entities.Streaming;

namespace Vora.Application.Streaming;

public sealed record StreamCommandMessage(string SessionId, string Command, string? Message);

public interface IStreamCommandManager
{
    Task<bool> SendAsync(Guid sessionId, string command, string? message);
}

public class StreamCommandManager(IStreamRepository streams, IClientNotifier notifier, IPlaybackWebhooks playbackWebhooks, IPlaybackAnnouncementGate announcements) : IStreamCommandManager
{
    public const string Stop = "stop";

    public async Task<bool> SendAsync(Guid sessionId, string command, string? message)
    {
        var session = await streams.GetSessionAsync(sessionId);
        if (session == null) return false;
        if (command == Stop && session.ExtraId == null) return await StopVideoAsync(session, message);
        if (session.EndedAt != null) return false;

        await NotifyAsync(session, command, message);
        return true;
    }

    private async Task<bool> StopVideoAsync(StreamSession session, string? message)
    {
        var wasPlaying = await announcements.ForDeviceAsync(session.ClientDeviceId, async () =>
        {
            var stopped = await streams.StopVideoSessionAsync(session.Id);
            if (stopped) await playbackWebhooks.StoppedAsync([session.Id]);
            return stopped;
        });

        await NotifyAsync(session, Stop, message);
        return wasPlaying;
    }

    private Task NotifyAsync(StreamSession session, string command, string? message) =>
        notifier.NotifyStreamCommandAsync(session.UserId, session.UserProfileId, new StreamCommandMessage(session.Id.ToString(), command, message));
}
