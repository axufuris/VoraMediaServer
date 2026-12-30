namespace Vora.Application.Templates;

public class ClientTemplateScheduleWatch
{
    private bool _started;
    private Guid? _activeScheduleId;

    public bool Changed(Guid? activeScheduleId)
    {
        var changed = _started && _activeScheduleId != activeScheduleId;
        _started = true;
        _activeScheduleId = activeScheduleId;
        return changed;
    }
}
