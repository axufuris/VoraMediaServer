import { useEffect, useRef } from 'react';
import { usePlayer } from '../../contexts/usePlayer';
import { playerCoversPage } from '../../utils/nowPlayingScreen';

export function useCloseWhenCovered(covered: boolean, close: () => void) {
    const coveredRef = useRef(covered);

    useEffect(() => {
        const wasCovered = coveredRef.current;
        coveredRef.current = covered;
        if (covered && !wasCovered) close();
    }, [covered, close]);
}

export function useCloseWhenPlayerExpands(close: () => void) {
    const { currentMedia, isMinimized, isFullscreen } = usePlayer();
    useCloseWhenCovered(playerCoversPage({ currentMedia, isMinimized, isFullscreen }), close);
}
