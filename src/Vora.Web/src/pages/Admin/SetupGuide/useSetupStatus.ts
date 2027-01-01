import { useCallback, useEffect, useState } from 'react';
import { aiSettingsService } from '../../../api/System/aiSettingsService';
import { backupsService } from '../../../api/System/backupsService';
import { emailAdminService } from '../../../api/System/emailAdminService';
import { remoteAccessService } from '../../../api/System/remoteAccessService';
import { signInProvidersAdminService } from '../../../api/Auth/signInProvidersAdminService';
import { requestAdminService } from '../../../api/Discovery/requestAdminService';
import { iptvAdminService } from '../../../api/Iptv/iptvAdminService';
import { readAlongService } from '../../../api/Books/readAlongService';
import { podcastService } from '../../../api/Podcasts/podcastService';
import type { CheckedStepId, SetupStatus } from './setupSummary';
import type { SetupStepId } from './setupSteps';

const CHECKS: Record<CheckedStepId, (serverId?: string) => Promise<boolean>> = {
    remote: async serverId => {
        const remote = await remoteAccessService.getRemoteAccessStatus(serverId);
        return remote.isEnabled && (!!remote.externalUrl || remote.manuallySpecifyPort || remote.reachable);
    },
    signin: async serverId => (await signInProvidersAdminService.list(serverId)).some(p => p.enabled),
    email: async serverId => {
        const email = await emailAdminService.getSettings(serverId);
        return email.emailEnabled && !!email.smtpHost?.trim();
    },
    requests: async serverId => (await requestAdminService.getServers(serverId)).some(s => s.isEnabled),
    livetv: async serverId => (await iptvAdminService.getPlaylists(serverId, 'Tv')).length > 0,
    radio: async serverId => (await iptvAdminService.getPlaylists(serverId, 'Radio')).length > 0,
    podcasts: async serverId => (await podcastService.getCatalog(serverId)).length > 0,
    readalong: async serverId => (await readAlongService.getOverview(serverId)).isOn,
    ai: async serverId => (await aiSettingsService.getStatus(serverId)).configured,
    backups: async serverId => (await backupsService.getSettings(serverId)).autoBackupEnabled,
};

const CHECKED_STEPS = Object.keys(CHECKS) as CheckedStepId[];

const isChecked = (id: SetupStepId): id is CheckedStepId => id in CHECKS;

export function useSetupStatus(serverId?: string) {
    const [status, setStatus] = useState<SetupStatus>({});

    const check = useCallback((ids: CheckedStepId[]) => {
        ids.forEach(id => {
            CHECKS[id](serverId)
                .catch(() => false)
                .then(isSetUp => setStatus(current => ({ ...current, [id]: isSetUp })));
        });
    }, [serverId]);

    useEffect(() => { check(CHECKED_STEPS); }, [check]);

    const refreshAfter = useCallback((left: SetupStepId, opened: SetupStepId) => {
        if (opened === 'done') check(CHECKED_STEPS);
        else if (isChecked(left)) check([left]);
    }, [check]);

    return { status, refreshAfter };
}
