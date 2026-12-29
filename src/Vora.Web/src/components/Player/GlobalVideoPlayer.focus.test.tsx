import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { PlayerContext, PlayerTimeContext, type PlayableMedia, type PlayerContextType } from '../../contexts/usePlayer';
import { profileService } from '../../api/Users/profileService';
import { mediaService } from '../../api/Media/mediaService';
import GlobalVideoPlayer from './GlobalVideoPlayer';

vi.mock('../../api/Media/mediaService', () => ({
    mediaService: {
        getMarkers: vi.fn(() => Promise.resolve([])),
        getMediaItem: vi.fn(() => Promise.resolve({ id: 'episode-1', title: 'Pilot', type: 'Episode', libraryId: 'library', collectionIds: [] })),
        getUpNext: vi.fn(() => Promise.resolve({ relatedLists: [] })),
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

function player(isMinimized = false): PlayerContextType {
    return {
        currentMedia: episode, isPlaying: true, isMinimized, volume: 1, sessionId: 'session-1',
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

function PageWithMiniPlayer({ onToggle, currentTime = 100 }: { onToggle: () => void; currentTime?: number }) {
    const [base] = useState(() => player(true));
    const [isMinimized, setMinimized] = useState(true);
    const [isPlaying, setPlaying] = useState(true);
    const [togglePlayPause] = useState(() => () => { setPlaying(playing => !playing); onToggle(); });
    return (
        <MemoryRouter>
            <PlayerContext.Provider value={{ ...base, isMinimized, isPlaying, setMinimized, togglePlayPause }}>
                <PlayerTimeContext.Provider value={{ currentTime, duration: 2700 }}>
                    <div data-vora-client="">
                        <input aria-label="Search" />
                        <span data-testid="start-from-page" onClick={() => setMinimized(false)} />
                        <GlobalVideoPlayer />
                    </div>
                </PlayerTimeContext.Provider>
            </PlayerContext.Provider>
        </MemoryRouter>
    );
}

const miniBarOpener = {
    title: () => screen.getByText('Pilot'),
    picture: () => document.querySelector('video')?.closest<HTMLElement>('div.cursor-pointer'),
    chevron: () => screen.getByRole('button', { name: 'Expand player' }),
};

const fillsOrPlays = (button: HTMLElement) =>
    [button.getAttribute('aria-label') || button.getAttribute('title') || button.textContent, button.classList.contains('vora-focus-fill') || button.classList.contains('vora-play-button')];

beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(profileService.getMyPlaybackPreferences).mockResolvedValue({ autoSkipIntro: false, autoSkipCredits: false, autoPlayNext: true, minimumCreditsSceneSeconds: 15 });
});

describe('focus in the web video player', () => {
    it('fills every control of the full-screen chrome, Play mixing its own fill, with no inline colour to beat the fill', async () => {
        renderPlayer(player(), 100);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Media info' })).toBeInTheDocument());

        for (const name of ['Close player', 'Minimize to mini-player', 'Media info', 'Quality and tracks']) {
            const button = screen.getByRole('button', { name });
            expect(fillsOrPlays(button)).toEqual([name, true]);
            expect([name, button.style.color, button.style.border]).toEqual([name, '', '']);
        }
        for (const button of screen.getAllByRole('button')) expect(fillsOrPlays(button)[1]).toBe(true);
        expect(screen.getByRole('button', { name: 'Pause' })).toHaveClass('vora-play-button');
        for (const slider of screen.getAllByRole('slider')) expect(slider).not.toHaveClass('vora-focus-fill');
    });

    it('fills every control of the mini bar', async () => {
        renderPlayer(player(true), 100);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());

        for (const button of screen.getAllByRole('button')) expect(fillsOrPlays(button)[1]).toBe(true);
    });

    it.each(['title', 'picture', 'chevron'] as const)('moves focus from a search box into the full player when the mini bar\'s %s opens it, so Space plays and pauses instead of typing', async opener => {
        const user = userEvent.setup();
        const onToggle = vi.fn();
        render(<PageWithMiniPlayer onToggle={onToggle} />);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());

        const search = screen.getByRole('textbox', { name: 'Search' });
        await user.click(search);
        await user.keyboard('pilot');
        const target = miniBarOpener[opener]();
        if (!target) throw new Error(`no ${opener} in the mini bar`);

        await user.click(target);

        expect(screen.queryByRole('button', { name: 'Expand player' })).toBeNull();
        const pause = screen.getByRole('button', { name: 'Pause' });
        expect(pause).toHaveFocus();
        expect(search).not.toHaveFocus();

        await user.keyboard(' ');
        expect(onToggle).toHaveBeenCalledTimes(1);
        expect(search).toHaveValue('pilot');
        expect(screen.getByRole('button', { name: 'Play' })).toHaveFocus();
    });

    it('leaves focus in the search box when the player opens from the page rather than the mini bar', async () => {
        const user = userEvent.setup();
        const onToggle = vi.fn();
        render(<PageWithMiniPlayer onToggle={onToggle} />);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());

        const search = screen.getByRole('textbox', { name: 'Search' });
        await user.click(search);
        await user.keyboard('pilot');
        fireEvent.click(screen.getByTestId('start-from-page'));

        expect(screen.getByRole('button', { name: 'Minimize to mini-player' })).toBeInTheDocument();
        expect(search).toHaveFocus();
        await user.keyboard(' ');
        expect(search).toHaveValue('pilot ');
        expect(onToggle).not.toHaveBeenCalled();
    });

    it('keeps focus in the player when the mini bar opens it on the Up Next screen, which has no full Play button', async () => {
        vi.mocked(mediaService.getUpNext).mockReturnValue(new Promise(() => { }));
        const user = userEvent.setup();
        render(<PageWithMiniPlayer onToggle={vi.fn()} currentTime={2690} />);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());
        const search = screen.getByRole('textbox', { name: 'Search' });
        await user.click(search);

        await user.click(screen.getByRole('button', { name: 'Expand player' }));

        const fullPlayer = document.querySelector<HTMLElement>('[data-vora-full-player]');
        expect(fullPlayer).not.toBeNull();
        expect(screen.queryByRole('button', { name: 'Pause' })).toBeNull();
        expect(fullPlayer).toHaveFocus();
        expect(search).not.toHaveFocus();
    });
});
