import { useCallback, useEffect, useState } from 'react';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import { useHeldReload, type HeldReload } from '../Books/Selecting/useSelection';
import { onSavedComic } from './savedPlace';

export function useComicChanges(libraryId?: string): [number, () => void, HeldReload['whileHeld']] {
    const [version, setVersion] = useState(0);
    const { reload, whileHeld } = useHeldReload(useCallback(() => setVersion(count => count + 1), []));
    useSignalREvent('ReadingStateChanged', reload);
    useSignalREvent('LibraryUpdated', useCallback((id: string) => {
        if (id.toLowerCase() === libraryId?.toLowerCase()) reload();
    }, [libraryId, reload]));
    useEffect(() => onSavedComic(reload), [reload]);
    return [version, reload, whileHeld];
}
