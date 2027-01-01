using Vora.Application.Settings;
using Vora.Application.Settings.Schedules;

namespace Vora.Api.Authentication;

public sealed class HttpViewerTimeZone(IHttpContextAccessor accessor) : IViewerTimeZone
{
    public const string Header = "X-Vora-Time-Zone";
    private const int LongestId = 64;

    public TimeZoneInfo? Zone =>
        accessor.HttpContext?.Request.Headers[Header].FirstOrDefault() is { Length: > 0 and <= LongestId } id && !string.IsNullOrWhiteSpace(id)
            ? ScheduleClock.Find(id)
            : null;
}
