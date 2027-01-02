import { useEffect, useState } from 'react';
import { profileService, type ProfileHoursVM } from '../api/Users/profileService';
import { profileIdForServer, tokenClaimsForServer } from '../api/client';
import { isOffline } from '../offline/offlineMode';
import { readAccess } from '../offline/downloadAccess';
import { closedMessage } from '../offline/openTimes';
import { readSavedProfile } from '../offline/savedProfiles';
import { browserTimeZone } from '../utils/serverSettingOptions';

const CHECK_EVERY_MS = 30_000;

const hasHours = (serverId?: string): boolean => {
    if (isOffline()) return true;
    const schedules = tokenClaimsForServer(serverId)?.accessSchedules;
    return typeof schedules === 'string' && schedules !== '' && schedules !== '[]';
};

const savedHours = async (serverId?: string): Promise<ProfileHoursVM> => {
    const profileId = profileIdForServer(serverId);
    const [access, profile] = profileId ? await Promise.all([readAccess(profileId), readSavedProfile(profileId)]) : [null, null];
    const message = closedMessage(access?.openTimes, profile?.name ?? 'This profile');
    return { isLimited: true, isOpen: message === null, message, timeZone: browserTimeZone() ?? 'UTC' };
};

export type AccessHours = 'open' | 'asking' | ProfileHoursVM;

// The server decides with its own clock; a device's clock can be set to anything. A server that can't say, such
// as an older one, counts as open: one that does check hours refuses the requests themselves.
export function useAccessHours(serverId?: string): AccessHours {
    const [answer, setAnswer] = useState<{ serverId?: string; hours: AccessHours }>(() => ({ serverId, hours: hasHours(serverId) ? 'asking' : 'open' }));
    if (answer.serverId !== serverId) {
        setAnswer({ serverId, hours: hasHours(serverId) ? 'asking' : 'open' });
    }

    useEffect(() => {
        let gone = false;
        const ask = async () => {
            let hours: AccessHours = 'open';
            if (hasHours(serverId)) {
                try {
                    const now = await (isOffline() ? savedHours(serverId) : profileService.getMyAccessHours(serverId));
                    if (!now.isOpen) hours = now;
                } catch {
                    hours = 'open';
                }
            }
            if (gone) return;
            setAnswer(prev => prev.serverId === serverId && prev.hours === 'open' && hours === 'open' ? prev : { serverId, hours });
        };
        void ask();
        const timer = window.setInterval(() => void ask(), CHECK_EVERY_MS);
        return () => {
            gone = true;
            window.clearInterval(timer);
        };
    }, [serverId]);

    return answer.hours;
}
