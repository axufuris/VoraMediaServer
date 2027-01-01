import { useEffect, useMemo, useState } from 'react';
import type { PlayableBook } from '../../utils/playables';
import { bookPlayable } from '../../utils/playables';
import { usePlayer, usePlayerTime } from '../../contexts/usePlayer';
import type { ReadAlongPlayer } from './BookReader';
import { setReadingAlong } from './readingAlong';

const BEFORE = 1;
const AFTER = 5;

export interface Narration {
    audiobook: PlayableBook;
    savedSeconds?: number;
}

export function useReadAlong(narration: Narration | undefined, serverId?: string): ReadAlongPlayer | undefined {
    const { currentMedia, isPlaying, playMedia, seek, setMinimized, togglePlayPause } = usePlayer();
    const { currentTime } = usePlayerTime();
    const [wanted, setWanted] = useState<number | null>(null);
    const loaded = narration !== undefined && currentMedia?.playbackContextType === 'Audiobook' && currentMedia.id === narration.audiobook.id;

    if (wanted !== null && loaded && currentTime >= wanted - BEFORE && currentTime <= wanted + AFTER) setWanted(null);

    const audiobookId = narration?.audiobook.id;
    useEffect(() => {
        if (!audiobookId) return;
        setReadingAlong(audiobookId);
        return () => setReadingAlong(null);
    }, [audiobookId]);

    return useMemo(() => {
        if (!narration) return undefined;
        const playFrom = (seconds: number) => {
            setWanted(seconds);
            if (!loaded) {
                playMedia(bookPlayable(narration.audiobook, serverId, seconds));
                setMinimized(true);
                return;
            }
            seek(seconds);
            if (!isPlaying) togglePlayPause();
        };
        return {
            seconds: wanted ?? currentTime,
            playing: loaded && isPlaying,
            started: loaded,
            savedSeconds: narration.savedSeconds,
            onToggle: from => (from === undefined ? togglePlayPause() : playFrom(from)),
            onSeek: playFrom,
        };
    }, [currentTime, isPlaying, loaded, narration, playMedia, seek, serverId, setMinimized, togglePlayPause, wanted]);
}
