import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { PlayerContext, PlayerTimeContext, type PlayableMedia, type PlayerContextType } from '../../contexts/usePlayer';
import { mediaService } from '../../api/Media/mediaService';
import { profileService } from '../../api/Users/profileService';
import GlobalVideoPlayer from './GlobalVideoPlayer';

vi.mock('../../api/Media/mediaService', () => ({
    mediaService: {
        getMarkers: vi.fn(() => Promise.resolve([])),
        getMediaItem: vi.fn(() => Promise.resolve({ id: 'episode-1', title: 'Pilot', type: 'Episode', libraryId: 'library', collectionIds: [] })),
        getUpNext: vi.fn(),
    },
}));
vi.mock('../../api/Users/profileService', () => ({
    profileService: { getMyPlaybackPreferences: vi.fn() },
}));
vi.mock('../../api/Streaming/streamingService', () => ({
    streamingService: { pingSession: vi.fn(), stopSession: vi.fn(), startSession: vi.fn(), rememberChoice: vi.fn(() => Promise.resolve({})), releaseSubtitleUrls: vi.fn() },
}));
vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));
vi.mock('../../hooks/useFeatureFlags', () => ({ useFeatureFlags: () => ({ subtitleSearch: false }) }));
vi.mock('../../hooks/useVideoThumbnails', () => ({
    useVideoThumbnails: () => ({ available: false, cues: [], width: 0, height: 0, imageFor: () => '', wholeSprite: () => Promise.resolve(null), findCue: () => null }),
}));
vi.mock('../../dialogs', () => ({
    useDialog: () => ({ alert: () => Promise.resolve(), confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));
vi.mock('./engine/WebVideoEngine', () => ({
    WebVideoEngine: class {
        readonly kind = 'web';
        load = vi.fn(() => Promise.resolve());
        unload = vi.fn();
        selectLocalTracks = () => false;
        canShowTextSubtitles = () => true;
        showTextSubtitle = vi.fn(() => Promise.resolve('shown'));
        hideTextSubtitle = vi.fn();
        setChromeState = vi.fn();
        setScrubSprite = vi.fn();
        read = () => ({ engine: 'web', droppedFrames: null, totalFrames: null, bufferedSeconds: null, bandwidthKbps: null });
        on = () => () => { };
    },
}));

const episode: PlayableMedia = {
    id: 'episode-1',
    title: 'Pilot',
    subtitle: 'S1 E1 - The Show',
    streamUrl: '/api/streaming/play/session-1?t=signed',
    sessionId: 'session-1',
    startPosition: 0,
    strategy: 'DirectPlay',
    videoTrackId: 'video-1',
    audioTrackId: 'audio-1',
};

function player(): PlayerContextType {
    return {
        currentMedia: episode, isPlaying: true, isMinimized: false, volume: 1, sessionId: 'session-1',
        playMedia: vi.fn(), playQueue: vi.fn(), addToQueue: vi.fn(), playNext: vi.fn(), nextTrack: vi.fn(), previousTrack: vi.fn(),
        jumpToQueueIndex: vi.fn(), hasNext: false, hasPrevious: false, queue: [], queueIndex: 0, isShuffled: false, toggleShuffle: vi.fn(),
        repeatMode: 'off', cycleRepeatMode: vi.fn(), togglePlayPause: vi.fn(), seek: vi.fn(), skipForward: vi.fn(), skipBackward: vi.fn(),
        setMinimized: vi.fn(), isFullscreen: false, toggleFullscreen: vi.fn(), setFullscreen: vi.fn(), closePlayer: vi.fn(() => Promise.resolve()),
        setVolume: vi.fn(), changeStreams: vi.fn(() => Promise.resolve()), videoRef: { current: null }, radioSeed: null, radioLabel: null,
        startRadio: vi.fn(), getAudioAnalyser: () => null, playIfWanted: vi.fn(), holdPlayWish: vi.fn(),
    };
}

function renderPlayer(context: PlayerContextType, currentTime: number) {
    const tree = (time: number) => (
        <MemoryRouter>
            <PlayerContext.Provider value={context}>
                <PlayerTimeContext.Provider value={{ currentTime: time, duration: 2700 }}>
                    <div data-vora-client="">
                        <GlobalVideoPlayer />
                    </div>
                </PlayerTimeContext.Provider>
            </PlayerContext.Provider>
        </MemoryRouter>
    );
    const view = render(tree(currentTime));
    return { ...view, at: (time: number) => view.rerender(tree(time)) };
}

const upNextHeading = () => screen.queryByRole('heading', { name: 'Up next' });
const currentTile = () => screen.queryByRole('button', { name: 'Watch Pilot full screen' });

beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(profileService.getMyPlaybackPreferences).mockResolvedValue({ autoSkipIntro: false, autoSkipCredits: false, autoPlayNext: true, minimumCreditsSceneSeconds: 15 });
    vi.mocked(mediaService.getUpNext).mockResolvedValue({
        nextItem: { id: 'episode-2', title: 'Second', type: 'Episode', seasonNumber: 1, episodeNumber: 2, tvShowTitle: 'The Show' },
        relatedLists: [],
    });
});

describe('the Up Next screen in the web player', () => {
    it('starts focus on the next episode and offers the playing video as a tile beside it', async () => {
        const context = player();
        renderPlayer(context, 2690);

        await waitFor(() => expect(screen.getByRole('button', { name: 'Second' })).toHaveFocus(), { timeout: 10_000 });
        expect(currentTile()).toHaveAttribute('tabindex', '0');
        expect(currentTile()).toContainElement(document.querySelector('video'));
    });

    it('goes back to full screen on a click, with the same video still playing, and stays there until the finish', async () => {
        const context = player();
        const view = renderPlayer(context, 2690);
        await waitFor(() => expect(upNextHeading()).toBeInTheDocument());
        const video = document.querySelector('video');

        fireEvent.click(currentTile() as HTMLElement);

        expect(upNextHeading()).toBeNull();
        expect(currentTile()).toBeNull();
        expect(document.querySelector('video')).toBe(video);
        expect(context.seek).not.toHaveBeenCalled();
        expect(context.togglePlayPause).not.toHaveBeenCalled();

        view.at(2600);
        view.at(2695);
        expect(upNextHeading()).toBeNull();

        act(() => { video?.dispatchEvent(new Event('ended')); });

        expect(upNextHeading()).toBeInTheDocument();
        expect(screen.getByText('Playing in 10s')).toBeInTheDocument();
        expect(currentTile()).toBeNull();
    });

    it('goes back to full screen with Enter on the tile', async () => {
        renderPlayer(player(), 2690);
        await waitFor(() => expect(upNextHeading()).toBeInTheDocument());

        fireEvent.keyDown(currentTile() as HTMLElement, { key: 'Enter' });

        expect(upNextHeading()).toBeNull();
    });

    it('leaves the plain arrows to focus while Up Next shows, instead of seeking', async () => {
        const context = player();
        renderPlayer(context, 2690);
        await waitFor(() => expect(upNextHeading()).toBeInTheDocument());

        fireEvent.keyDown(window, { key: 'ArrowLeft' });

        expect(context.skipBackward).not.toHaveBeenCalled();
    });
});
