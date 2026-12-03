import { useEffect, useState, type RefObject } from 'react';

// Captions a broadcast carries inside its video (CEA-608/708) reach the
// <video> element as text tracks added once the first caption arrives, with
// no subtitle track in the playlist, so hls.js's SUBTITLE_TRACKS_UPDATED
// never announces them.
export function useEmbeddedCaptionTracks(videoRef: RefObject<HTMLVideoElement | null>): boolean {
    const [offered, setOffered] = useState(false);

    useEffect(() => {
        const tracks = videoRef.current?.textTracks;
        if (!tracks) return;
        const onAddTrack = (event: Event) => {
            const kind = (event as TrackEvent).track?.kind;
            if (kind === 'captions' || kind === 'subtitles') setOffered(true);
        };
        tracks.addEventListener('addtrack', onAddTrack);
        return () => tracks.removeEventListener('addtrack', onAddTrack);
    }, [videoRef]);

    return offered;
}
