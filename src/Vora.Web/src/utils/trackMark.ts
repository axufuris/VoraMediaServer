export type TrackMark = 'playing' | 'paused' | 'resume';

export function trackMark(isCurrent: boolean, isPlaying: boolean, isResume: boolean): TrackMark | undefined {
    if (isCurrent) return isPlaying ? 'playing' : 'paused';
    return isResume ? 'resume' : undefined;
}

export const markedTrackClass = (mark: TrackMark | undefined) => (mark ? 'vora-track-marked' : '');
