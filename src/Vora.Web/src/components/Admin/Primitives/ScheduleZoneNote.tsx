import { isOwnTimeZone, timeZoneLabel } from '../../../utils/scheduleTimeZones';

// A schedule is shown in the viewer's own time zone. This says so when somebody set it in another one.
export default function ScheduleZoneNote({ setIn }: { setIn?: string | null }) {
    if (!setIn || isOwnTimeZone(setIn)) return null;
    return <p className="mt-1.5 text-xs text-[var(--vora-text-muted)]">Shown in your time zone. It was set in {timeZoneLabel(setIn)}.</p>;
}
