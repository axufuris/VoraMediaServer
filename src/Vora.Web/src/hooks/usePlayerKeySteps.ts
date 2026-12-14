import { useCallback, useMemo, useSyncExternalStore } from 'react';
import { currentSavedPlayerKeySteps, playerKeyStepsFrom, type PlayerKeySteps } from '../utils/playerKeys';
import { onPlaybackPrefsChanged } from '../utils/playbackPrefsEvents';

export function usePlayerKeySteps(serverId?: string): PlayerKeySteps {
    const saved = useSyncExternalStore(onPlaybackPrefsChanged, useCallback(() => currentSavedPlayerKeySteps(serverId), [serverId]));
    return useMemo(() => playerKeyStepsFrom(saved), [saved]);
}
