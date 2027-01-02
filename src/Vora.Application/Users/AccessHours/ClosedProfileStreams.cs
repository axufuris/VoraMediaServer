using Microsoft.Extensions.Logging;
using Vora.Application.Logging;
using Vora.Application.Streaming;

namespace Vora.Application.Users.AccessHours;

public interface IClosedProfileStreams
{
    Task<int> StopAsync();
}

public class ClosedProfileStreams(IProfileHours hours, IStreamRepository streams, IStreamCommandManager commands, ILogger<ClosedProfileStreams> logger) : IClosedProfileStreams
{
    public async Task<int> StopAsync()
    {
        var closed = hours.Closed().ToDictionary(status => status.ProfileId);
        if (closed.Count == 0) return 0;

        var playing = await streams.GetActiveSessionsOfProfilesAsync(closed.Keys);
        foreach (var (sessionId, profileId) in playing)
        {
            var status = closed[profileId];
            await commands.SendAsync(sessionId, StreamCommandManager.Stop, $"{HoursMessage.Title}. {status.Message}");
            logger.LogInformation("Stopped a stream of {Profile}: its allowed hours are over.", LogValue.SingleLine(status.ProfileName));
        }
        return playing.Count;
    }
}
