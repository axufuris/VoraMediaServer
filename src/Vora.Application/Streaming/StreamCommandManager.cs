using Vora.Application.Analysis;

namespace Vora.Application.Streaming;

public sealed record StreamCommandMessage(string SessionId, string Command, string? Message);

public interface IStreamCommandManager
{
    Task<bool> SendAsync(Guid sessionId, string command, string? message);
}

public class StreamCommandManager(IStreamRepository streams, IClientNotifier notifier) : IStreamCommandManager
{
    public const string Stop = "stop";

    public async Task<bool> SendAsync(Guid sessionId, string command, string? message)
    {
        var session = await streams.GetSessionAsync(sessionId);
        if (session == null) return false;
        if (session.EndedAt != null)
        {
            if (command == Stop && session.ExtraId == null) await streams.StopVideoSessionAsync(sessionId);
            return false;
        }

        await notifier.NotifyStreamCommandAsync(session.UserId, session.UserProfileId, new StreamCommandMessage(sessionId.ToString(), command, message));
        return true;
    }
}
