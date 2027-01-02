import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { PlayerContext, PlayerTimeContext, type PlayableMedia, type PlayerContextType } from '../../contexts/usePlayer';
import { PlaybackTransportContext } from '../../contexts/usePlaybackTransport';
import { fakeDesktopBridge, type FakeDesktopBridge } from '../../test/fakeDesktopBridge';
import { mediaService } from '../../api/Media/mediaService';
import { getDesktopPlaybackState, loadDesktopPlayback, releaseBuiltInPlayer } from '../../desktop/desktopPlayback';
import type { PlaybackTransport } from './engine/PlaybackEngine';
import DesktopPlaybackHost, { CHROME_STATE_INTERVAL_MS } from './DesktopPlaybackHost';

const confirm = vi.fn(() => Promise.resolve(true));

vi.mock('../../api/Media/mediaService', () => ({
    mediaService: {
        getMarkers: vi.fn(() => Promise.resolve([])),
        getMediaItem: vi.fn(() => Promise.resolve({ id: 'movie', title: 'Feature', type: 'Movie', libraryId: 'library', collectionIds: [] })),
        getUpNext: vi.fn(() => Promise.resolve({ relatedLists: [] })),
    },
}));
vi.mock('../../api/Users/profileService', () => ({
    profileService: { getMyPlaybackPreferences: vi.fn(() => Promise.resolve({ autoSkipIntro: false, autoSkipCredits: false, autoPlayNext: true, minimumCreditsSceneSeconds: 15 })) },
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
    useDialog: () => ({ alert: () => Promise.resolve(), confirm, prompt: () => Promise.resolve(null) }),
}));

const movie: PlayableMedia = {
    id: 'movie',
    title: 'Feature',
    streamUrl: '/api/streaming/play/session-1?t=signed',
    sessionId: 'session-1',
    startPosition: 120,
    strategy: 'DirectPlay',
    videoTrackId: 'video-1',
    audioTrackId: 'audio-1',
};

function player(): PlayerContextType {
    return {
        currentMedia: movie, isPlaying: true, isMinimized: false, volume: 1, sessionId: 'session-1',
        playMedia: vi.fn(), playQueue: vi.fn(), addToQueue: vi.fn(), playNext: vi.fn(), nextTrack: vi.fn(), previousTrack: vi.fn(),
        jumpToQueueIndex: vi.fn(), hasNext: false, hasPrevious: false, queue: [], queueIndex: 0, isShuffled: false, toggleShuffle: vi.fn(),
        repeatMode: 'off', cycleRepeatMode: vi.fn(), togglePlayPause: vi.fn(), seek: vi.fn(), skipForward: vi.fn(), skipBackward: vi.fn(),
        setMinimized: vi.fn(), isFullscreen: false, toggleFullscreen: vi.fn(), setFullscreen: vi.fn(), closePlayer: vi.fn(() => Promise.resolve()),
        setVolume: vi.fn(), changeStreams: vi.fn(() => Promise.resolve()), videoRef: { current: null }, radioSeed: null, radioLabel: null,
        startRadio: vi.fn(), getAudioAnalyser: () => null, playIfWanted: vi.fn(), holdPlayWish: vi.fn(),
    };
}

function Address() {
    return <output data-testid="address">{useLocation().pathname}</output>;
}

function renderHost(fake: FakeDesktopBridge, context: PlayerContextType = player(), currentTime = 130) {
    const attached: PlaybackTransport[] = [];
    const attachTransport = vi.fn((transport: PlaybackTransport) => {
        attached.push(transport);
        return () => { };
    });
    const view = render(
        <MemoryRouter>
            <Address />
            <PlayerContext.Provider value={context}>
                <PlayerTimeContext.Provider value={{ currentTime, duration: 7200 }}>
                    <PlaybackTransportContext.Provider value={{ attachTransport, attachTimeline: vi.fn() }}>
                        <DesktopPlaybackHost bridge={fake.bridge} />
                    </PlaybackTransportContext.Provider>
                </PlayerTimeContext.Provider>
            </PlayerContext.Provider>
        </MemoryRouter>,
    );
    return { ...view, context, attached };
}

beforeEach(() => {
    vi.clearAllMocks();
    confirm.mockResolvedValue(true);
});

afterEach(() => {
    releaseBuiltInPlayer();
    delete window.voraDesktop;
    vi.useRealTimers();
});

describe('the desktop playback host', () => {
    it('hands its engine to the player and opens mpv at the resume position', async () => {
        const fake = fakeDesktopBridge();
        const { attached } = renderHost(fake);

        expect(attached).toHaveLength(1);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalledWith(expect.objectContaining({ startSeconds: 120, title: 'Feature' })));
    });

    it('closes mpv when it goes away', async () => {
        const fake = fakeDesktopBridge();
        const { unmount } = renderHost(fake);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());

        unmount();

        expect(fake.bridge.player.close).toHaveBeenCalled();
    });

    it('turns what the viewer does in the mpv chrome into the web player calls', async () => {
        const fake = fakeDesktopBridge();
        const { context } = renderHost(fake);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());

        act(() => fake.emit({ type: 'intent', intent: { type: 'toggle-pause' } }));
        act(() => fake.emit({ type: 'intent', intent: { type: 'seek', to: 900 } }));
        act(() => fake.emit({ type: 'intent', intent: { type: 'exit' } }));

        expect(context.togglePlayPause).toHaveBeenCalled();
        expect(context.seek).toHaveBeenCalledWith(900);
        expect(context.closePlayer).toHaveBeenCalled();
    });

    it('hides Up Next until the end when the viewer keeps watching from the mpv chrome', async () => {
        vi.mocked(mediaService.getUpNext).mockResolvedValue({
            nextItem: { id: 'sequel', title: 'Sequel', type: 'Movie' },
            relatedLists: [],
        });
        const fake = fakeDesktopBridge();
        renderHost(fake, player(), 7195);
        const lastState = () => vi.mocked(fake.bridge.player.setChromeState).mock.calls.at(-1)?.[0];
        await waitFor(() => expect(lastState()?.upNext).toMatchObject({ title: 'Sequel', dismissible: true }));

        act(() => fake.emit({ type: 'intent', intent: { type: 'dismiss-up-next' } }));

        await waitFor(() => expect(lastState()?.upNext).toBeNull());
    });

    const lists = {
        relatedLists: [{
            title: 'More in Features',
            items: [{ id: 'second', title: 'Second Feature', type: 'Movie' }, { id: 'show', title: 'The Series', type: 'TvShow' }],
        }],
    };

    it('closes mpv and shows the whole Up next screen when a video ends with nothing starting by itself', async () => {
        vi.mocked(mediaService.getUpNext).mockResolvedValue(lists);
        const fake = fakeDesktopBridge();
        const { context } = renderHost(fake, player(), 7200);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());
        expect(screen.queryByText('More in Features')).toBeNull();

        act(() => fake.emit({ type: 'ended' }));

        expect(await screen.findByText('More in Features')).toBeInTheDocument();
        expect(screen.getByText('Second Feature')).toBeInTheDocument();
        expect(fake.bridge.player.close).toHaveBeenCalledTimes(1);
        act(() => fake.emit({ type: 'closed' }));
        expect(context.closePlayer).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: 'Close up-next overlay' }));
        expect(context.closePlayer).toHaveBeenCalled();
    });

    it("opens a show's page from the Up next screen", async () => {
        vi.mocked(mediaService.getUpNext).mockResolvedValue(lists);
        const fake = fakeDesktopBridge();
        const { context } = renderHost(fake, player(), 7200);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());
        act(() => fake.emit({ type: 'ended' }));

        fireEvent.click(await screen.findByText('The Series'));

        expect(context.closePlayer).toHaveBeenCalled();
        expect(screen.getByTestId('address').textContent).toContain('show');
    });

    it('stays in mpv while the next episode is about to start, until the viewer cancels it', async () => {
        vi.mocked(mediaService.getUpNext).mockResolvedValue({ ...lists, nextItem: { id: 'next', title: 'Next Episode', type: 'Episode' } });
        const fake = fakeDesktopBridge();
        renderHost(fake, player(), 7200);
        const lastState = () => vi.mocked(fake.bridge.player.setChromeState).mock.calls.at(-1)?.[0];
        await waitFor(() => expect(lastState()?.upNext).toMatchObject({ title: 'Next Episode' }));

        act(() => fake.emit({ type: 'ended' }));
        expect(screen.queryByText('More in Features')).toBeNull();
        expect(fake.bridge.player.close).not.toHaveBeenCalled();

        act(() => fake.emit({ type: 'intent', intent: { type: 'cancel-up-next' } }));
        expect(await screen.findByText('More in Features')).toBeInTheDocument();
        expect(fake.bridge.player.close).toHaveBeenCalledTimes(1);
    });

    it('stays in mpv when a video ends with nothing to suggest', async () => {
        vi.mocked(mediaService.getUpNext).mockResolvedValue({ relatedLists: [] });
        const fake = fakeDesktopBridge();
        renderHost(fake, player(), 7200);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());

        act(() => fake.emit({ type: 'ended' }));

        expect(fake.bridge.player.close).not.toHaveBeenCalled();
        expect(screen.getByText('Playing in the Vora player')).toBeInTheDocument();
    });

    it('offers the built-in player when mpv cannot start, and restarts the session there', async () => {
        const fake = fakeDesktopBridge();
        window.voraDesktop = fake.bridge;
        await loadDesktopPlayback();
        const { context } = renderHost(fake);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());

        act(() => fake.emit({ type: 'error', message: 'vo/gpu-next: could not create a Vulkan device' }));

        await waitFor(() => expect(context.changeStreams).toHaveBeenCalledWith('video-1', 'audio-1', 'none', undefined));
        expect(confirm).toHaveBeenCalledWith(expect.objectContaining({ message: "Couldn't start the Vora player — play with the built-in player instead?" }));
        expect(getDesktopPlaybackState().builtInPlayerForced).toBe(true);
        expect(fake.bridge.player.close).toHaveBeenCalled();
    });

    it('closes the player when the viewer turns the built-in player down', async () => {
        confirm.mockResolvedValue(false);
        const fake = fakeDesktopBridge();
        const { context } = renderHost(fake);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());

        act(() => fake.emit({ type: 'error', message: 'mpv crashed' }));

        await waitFor(() => expect(context.closePlayer).toHaveBeenCalled());
        expect(context.changeStreams).not.toHaveBeenCalled();
    });

    it('sends the chrome state at most ten times a second, and only when it changed', async () => {
        vi.useFakeTimers({ shouldAdvanceTime: true });
        const fake = fakeDesktopBridge();
        renderHost(fake);
        await waitFor(() => expect(fake.bridge.player.open).toHaveBeenCalled());
        await act(async () => { await Promise.resolve(); });

        act(() => { vi.advanceTimersByTime(CHROME_STATE_INTERVAL_MS); });
        const sent = vi.mocked(fake.bridge.player.setChromeState).mock.calls.length;
        expect(sent).toBeGreaterThan(0);
        expect(vi.mocked(fake.bridge.player.setChromeState).mock.calls[0][0]).toMatchObject({ title: 'Feature', status: 'loading' });

        act(() => { vi.advanceTimersByTime(CHROME_STATE_INTERVAL_MS * 5); });
        expect(vi.mocked(fake.bridge.player.setChromeState).mock.calls.length).toBe(sent);
    });
});
