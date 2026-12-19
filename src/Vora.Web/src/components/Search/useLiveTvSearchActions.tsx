import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';
import type { TaggedLiveTvSearchResult } from '../../api/Discovery/searchService';
import { liveTvResultKey } from '../../utils/liveTvSearchLabels';
import { dvrService } from '../../api/Iptv/dvrService';
import { featureFlagsService } from '../../api/System/featureFlagsService';
import { userService } from '../../api/Users/userService';
import { profileIdForServer, tokenClaimsForServer, userIdForServer } from '../../api/client';
import { usePlayer } from '../../contexts/usePlayer';
import { useDialog } from '../../dialogs';
import { channelPlayable } from '../../utils/playables';
import { serverVault } from '../../utils/serverVault';
import { formatTime } from '../../utils/serverTime';
import GuideProgramModal from '../Iptv/GuideProgramModal';

const truthy = (value: unknown): boolean => value === true || value === 'True' || value === 'true' || value === '1' || value === 1;

const recordClaim = (serverId: string): boolean => {
    const claims = tokenClaimsForServer(serverId);
    return !!claims && (truthy(claims.isAdmin) || truthy(claims.canRecordLiveTv));
};

async function canRecordOn(serverId: string): Promise<boolean> {
    const [account, flags] = await Promise.allSettled([
        (async () => {
            const userId = userIdForServer(serverId);
            if (!userId) return recordClaim(serverId);
            const user = await userService.getUserAccount(userId, serverId);
            return !!user.isAdmin || !!user.canRecordLiveTv;
        })(),
        featureFlagsService.getFeatureFlags(serverId),
    ]);
    const mayRecord = account.status === 'fulfilled' ? account.value : recordClaim(serverId);
    const dvrOn = flags.status === 'fulfilled' ? flags.value.dvr : true;
    return mayRecord && dvrOn;
}

export interface LiveTvSearchActions {
    play: (result: TaggedLiveTvSearchResult) => void;
    open: (result: TaggedLiveTvSearchResult) => void;
    canRecord: (result: TaggedLiveTvSearchResult) => boolean;
    isScheduled: (result: TaggedLiveTvSearchResult) => boolean;
    modal: ReactNode;
}

export function useLiveTvSearchActions(results: TaggedLiveTvSearchResult[]): LiveTvSearchActions {
    const { playMedia } = usePlayer();
    const dialog = useDialog();
    const [recordAllowed, setRecordAllowed] = useState<Record<string, boolean>>({});
    const [scheduledKeys, setScheduledKeys] = useState<Set<string>>(() => new Set());
    const [opened, setOpened] = useState<TaggedLiveTvSearchResult | null>(null);

    const serverIds = useMemo(() => [...new Set(results.map(r => r.serverId))].sort().join(','), [results]);

    useEffect(() => {
        if (!serverIds) return;
        let cancelled = false;
        for (const id of serverIds.split(',')) {
            canRecordOn(id)
                .then(allowed => { if (!cancelled) setRecordAllowed(prev => (prev[id] === allowed ? prev : { ...prev, [id]: allowed })); })
                .catch(err => console.warn('Could not check recording permission', err));
        }
        return () => { cancelled = true; };
    }, [serverIds]);

    const play = useCallback((result: TaggedLiveTvSearchResult) => {
        const onNow = result.isLive ? result.program?.title : null;
        playMedia(channelPlayable(result.channel, onNow, result.serverId));
    }, [playMedia]);

    const open = useCallback((result: TaggedLiveTvSearchResult) => {
        if (!result.program) {
            play(result);
            return;
        }
        setOpened(result);
    }, [play]);

    const schedule = async (result: TaggedLiveTvSearchResult, isSeries: boolean, keepMaxEpisodes = 0) => {
        const program = result.program;
        if (!program) return;
        const profileId = profileIdForServer(result.serverId) ?? serverVault.getServer(result.serverId)?.profileId;
        if (!profileId) return;
        try {
            await dvrService.scheduleRecording(profileId, result.channel.id, program.title, program.id, isSeries, keepMaxEpisodes, result.serverId);
            setScheduledKeys(prev => new Set(prev).add(liveTvResultKey(result)));
            setOpened(null);
            await dialog.alert({ title: 'Recording scheduled', message: `${program.title} will be recorded.` });
        } catch (error) {
            const status = (error as { response?: { status?: number } }).response?.status;
            await dialog.alert(status === 403
                ? { title: 'Permission Denied', message: 'You do not have permission to record Live TV.' }
                : { title: 'Scheduling Failed', message: 'Failed to schedule recording. Tuner limits may be full or storage quota exceeded.' });
        }
    };

    const modal = opened?.program ? (
        <GuideProgramModal
            channel={opened.channel}
            program={opened.program}
            canRecord={recordAllowed[opened.serverId] ?? false}
            formatTimeRange={p => `${formatTime(p.startTime)} - ${formatTime(p.endTime)}`}
            onPlay={() => { play(opened); setOpened(null); }}
            onRecordEpisode={() => schedule(opened, false)}
            onRecordSeries={retention => schedule(opened, true, retention)}
            onCancel={() => setOpened(null)}
        />
    ) : null;

    return {
        play,
        open,
        canRecord: result => recordAllowed[result.serverId] ?? false,
        isScheduled: result => result.recordingScheduled || scheduledKeys.has(liveTvResultKey(result)),
        modal,
    };
}
