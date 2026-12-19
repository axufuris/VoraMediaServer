namespace Vora.Application.Iptv;

public interface IDvrConversions
{
    Task StopAsync(Guid sessionId);
}
