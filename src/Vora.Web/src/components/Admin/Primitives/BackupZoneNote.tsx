import type { BackupSettingsVM } from '../../../api/System/backupsService';
import { isOwnTimeZone, timeZoneLabel } from '../../../utils/scheduleTimeZones';
import ScheduleZoneNote from './ScheduleZoneNote';

// A monthly backup whose day has no number in the viewer's time zone comes in the one it was set in.
export default function BackupZoneNote({ settings }: { settings: BackupSettingsVM }) {
    const shownIn = settings.scheduleTimeZone;
    return shownIn && !isOwnTimeZone(shownIn)
        ? <p className="text-xs text-[var(--vora-text-muted)]">These times are in {timeZoneLabel(shownIn)}, where the backup was set.</p>
        : <ScheduleZoneNote setIn={settings.setInTimeZone} />;
}
