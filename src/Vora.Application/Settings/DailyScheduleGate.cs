namespace Vora.Application.Settings;

public sealed class DailyScheduleGate
{
    private (TimeSpan Time, string? Zone)? _armedFor;
    private DateTime _lastRunDate = DateTime.MinValue;

    // `now` is the clock in `zone`. A time moved to another zone counts as a new time.
    public bool IsDue(TimeSpan scheduledTime, DateTime now, string? zone = null)
    {
        if (_armedFor != (scheduledTime, zone))
        {
            _armedFor = (scheduledTime, zone);
            _lastRunDate = now.TimeOfDay >= scheduledTime ? now.Date : DateTime.MinValue;
        }

        return now.TimeOfDay >= scheduledTime && _lastRunDate < now.Date;
    }

    public void MarkRan(DateTime now) => _lastRunDate = now.Date;
}
