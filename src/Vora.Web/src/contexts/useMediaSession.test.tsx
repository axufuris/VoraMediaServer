import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { renderHook } from '@testing-library/react';
import { useMediaSession, type MediaSessionControls } from './useMediaSession';
import type { PlayableMedia } from './usePlayer';
import { mediaSessionDetailsFor, positionStateFor } from '../utils/mediaSessionMetadata';

class FakeMetadata {
    title: string;
    artist: string;
    album: string;
    artwork: MediaImage[];
    constructor(init: MediaMetadataInit) {
        this.title = init.title ?? '';
        this.artist = init.artist ?? '';
        this.album = init.album ?? '';
        this.artwork = [...(init.artwork ?? [])];
    }
}

interface FakeSession {
    metadata: FakeMetadata | null;
    playbackState: MediaSessionPlaybackState;
    handlers: Map<MediaSessionAction, MediaSessionActionHandler>;
    positions: MediaPositionState[];
    setActionHandler: (action: MediaSessionAction, handler: MediaSessionActionHandler | null) => void;
    setPositionState: (state: MediaPositionState) => void;
}

function fakeSession(): FakeSession {
    const session: FakeSession = {
        metadata: null,
        playbackState: 'none',
        handlers: new Map(),
        positions: [],
        setActionHandler: (action, handler) => {
            if (handler) session.handlers.set(action, handler);
            else session.handlers.delete(action);
        },
        setPositionState: state => { session.positions.push(state); },
    };
    return session;
}

let session: FakeSession;

beforeEach(() => {
    session = fakeSession();
    Object.defineProperty(navigator, 'mediaSession', { value: session, configurable: true });
    vi.stubGlobal('MediaMetadata', FakeMetadata);
});

afterEach(() => {
    vi.unstubAllGlobals();
    Reflect.deleteProperty(navigator, 'mediaSession');
});

const song: PlayableMedia = {
    id: 'song',
    title: 'Call You Mine',
    subtitle: 'The Chainsmokers — World War Joy',
    posterUrl: '/api/artwork/custom/album.jpg',
    streamUrl: '/song',
    playbackContextType: 'Music',
};

function controls(overrides: Partial<MediaSessionControls> = {}): MediaSessionControls {
    return {
        currentMedia: song,
        isPlaying: true,
        currentTime: 33,
        duration: 217,
        canGoNext: true,
        togglePlayPause: vi.fn(),
        seek: vi.fn(),
        skipForward: vi.fn(),
        skipBackward: vi.fn(),
        nextTrack: vi.fn(),
        previousTrack: vi.fn(),
        ...overrides,
    };
}

function press(action: MediaSessionAction, details: Partial<MediaSessionActionDetails> = {}) {
    const handler = session.handlers.get(action);
    if (!handler) throw new Error(`no handler for ${action}`);
    handler({ action, ...details });
}

describe('useMediaSession', () => {
    it('shows the song with its artist, album and artwork', () => {
        renderHook(() => useMediaSession(controls()));

        expect(session.metadata?.title).toBe('Call You Mine');
        expect(session.metadata?.artist).toBe('The Chainsmokers');
        expect(session.metadata?.album).toBe('World War Joy');
        expect(session.metadata?.artwork[0].src).toBe(new URL('/api/artwork/custom/album.jpg', document.baseURI).href);
        expect(session.playbackState).toBe('playing');
    });

    it('sends Next and Previous from the lock screen or Bluetooth to the queue', () => {
        const c = controls();
        renderHook(() => useMediaSession(c));

        press('nexttrack');
        press('previoustrack');

        expect(c.nextTrack).toHaveBeenCalledTimes(1);
        expect(c.previousTrack).toHaveBeenCalledTimes(1);
    });

    it('offers no Next on the last song of a queue that does not repeat', () => {
        renderHook(() => useMediaSession(controls({ canGoNext: false })));

        expect(session.handlers.has('nexttrack')).toBe(false);
        expect(session.handlers.has('previoustrack')).toBe(true);
    });

    it('seeks, and skips by the device step when the system gives no offset', () => {
        const c = controls();
        renderHook(() => useMediaSession(c));

        press('seekto', { seekTime: 90 });
        press('seekforward');
        press('seekbackward', { seekOffset: 5 });

        expect(c.seek).toHaveBeenCalledWith(90);
        expect(c.skipForward).toHaveBeenCalledWith(30);
        expect(c.skipBackward).toHaveBeenCalledWith(5);
    });

    it('plays and pauses only when that changes something', () => {
        const c = controls({ isPlaying: true });
        renderHook(() => useMediaSession(c));

        press('play');
        expect(c.togglePlayPause).not.toHaveBeenCalled();
        press('pause');
        expect(c.togglePlayPause).toHaveBeenCalledTimes(1);
    });

    it('reports the position so the system seek bar follows', () => {
        renderHook(() => useMediaSession(controls()));

        expect(session.positions.at(-1)).toEqual({ duration: 217, position: 33, playbackRate: 1 });
    });

    it('gives a podcast seeking but no track skipping', () => {
        renderHook(() => useMediaSession(controls({ currentMedia: { ...song, subtitle: 'The Show', playbackContextType: 'Podcast' } })));

        expect(session.metadata?.artist).toBe('The Show');
        expect(session.handlers.has('seekforward')).toBe(true);
        expect(session.handlers.has('nexttrack')).toBe(false);
        expect(session.handlers.has('previoustrack')).toBe(false);
    });

    it('gives live radio play and pause only', () => {
        renderHook(() => useMediaSession(controls({ currentMedia: { ...song, playbackContextType: 'LiveRadio' } })));

        expect([...session.handlers.keys()].sort()).toEqual(['pause', 'play', 'stop']);
        expect(session.positions).toEqual([]);
    });

    it('leaves video to the video player', () => {
        renderHook(() => useMediaSession(controls({ currentMedia: { ...song, playbackContextType: 'Video' } })));

        expect(session.metadata).toBeNull();
        expect(session.handlers.size).toBe(0);
    });

    it('clears the session when the player closes', () => {
        const { rerender } = renderHook((c: MediaSessionControls) => useMediaSession(c), { initialProps: controls() });

        rerender(controls({ currentMedia: null, isPlaying: false }));

        expect(session.metadata).toBeNull();
        expect(session.handlers.size).toBe(0);
        expect(session.playbackState).toBe('none');
    });
});

describe('mediaSessionDetailsFor', () => {
    it('leaves the album empty when the song has only an artist', () => {
        expect(mediaSessionDetailsFor({ title: 'Song', subtitle: 'Artist', playbackContextType: 'Music' }, 'https://vora.example/')).toEqual({
            title: 'Song',
            artist: 'Artist',
            album: '',
            artworkUrl: undefined,
        });
    });
});

describe('positionStateFor', () => {
    it('reports nothing before the length is known', () => {
        expect(positionStateFor(0, NaN)).toBeNull();
        expect(positionStateFor(0, Infinity)).toBeNull();
    });

    it('keeps the position inside the length', () => {
        expect(positionStateFor(250, 217)).toEqual({ duration: 217, position: 217, playbackRate: 1 });
    });
});
