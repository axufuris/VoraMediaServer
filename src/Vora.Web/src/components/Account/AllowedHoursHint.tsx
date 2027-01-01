import { useEffect, useState } from 'react';
import { profileService } from '../../api/Users/profileService';

export default function AllowedHoursHint({ serverId }: { serverId?: string }) {
    const [timeZone, setTimeZone] = useState<string | null>(null);

    useEffect(() => {
        let gone = false;
        profileService.getMyAccessHours(serverId)
            .then(hours => { if (!gone) setTimeZone(hours.timeZone); })
            .catch(() => { /* The hint still reads without the name. */ });
        return () => { gone = true; };
    }, [serverId]);

    return (
        <p className="mt-2 text-xs text-[var(--vora-text-muted)]">
            Outside these times the profile can't browse or play anything, in any app, and whatever is playing stops. Times are in the server's time zone{timeZone ? ` (${timeZone})` : ''}. An end time earlier than the start runs past midnight into the next day.
        </p>
    );
}
