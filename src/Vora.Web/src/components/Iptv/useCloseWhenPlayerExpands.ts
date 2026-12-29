import { useEffect, useRef } from 'react';
import { usePlayer } from '../../contexts/usePlayer';

export function useCloseWhenPlayerExpands(close: () => void) {
    const { currentMedia, isMinimized } = usePlayer();
    const playerCoversPage = !!currentMedia && !isMinimized;
    const coveredRef = useRef(playerCoversPage);

    useEffect(() => {
        const wasCovered = coveredRef.current;
        coveredRef.current = playerCoversPage;
        if (playerCoversPage && !wasCovered) close();
    }, [playerCoversPage, close]);
}
