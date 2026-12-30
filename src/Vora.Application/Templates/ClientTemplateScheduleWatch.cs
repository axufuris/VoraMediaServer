namespace Vora.Application.Templates;

public class ClientTemplateScheduleWatch
{
    private bool _started;
    private IReadOnlyList<Guid> _active = [];

    public bool Changed(IReadOnlyList<Guid> active)
    {
        var changed = _started && !_active.SequenceEqual(active);
        _started = true;
        _active = active;
        return changed;
    }
}
