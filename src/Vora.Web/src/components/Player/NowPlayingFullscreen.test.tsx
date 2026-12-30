import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import NowPlayingFullscreen from './NowPlayingFullscreen';
import { PlayerContext, PlayerTimeContext, type PlayableMedia, type PlayerContextType } from '../../contexts/usePlayer';
import { SleepTimerContext, type SleepTimerContextType } from '../../contexts/useSleepTimer';
import type { LyricsVM, TrackInfoVM } from '../../api/Music/musicService';
import { declarationsOf, readTokensCss, ruleComesAfter } from '../../test/cssRules';

const visibleText = (element: HTMLElement) => Array.from(element.childNodes)
    .filter(node => !(node instanceof HTMLElement && node.classList.contains('sr-only')))
    .map(node => node.textContent)
    .join('')
    .trim();

const getTrackLyrics = vi.fn<(trackId: string, serverId?: string) => Promise<LyricsVM | null>>();
const getTrackInfo = vi.fn<(trackId: string, serverId?: string) => Promise<TrackInfoVM | null>>(() => Promise.resolve(null));
const addToPlaylist = vi.fn<(...args: unknown[]) => Promise<void>>(() => Promise.resolve());
const createPlaylistFromQueue = vi.fn<(name: string, ids: string[], serverId?: string) => Promise<{ id: string }>>(() => Promise.resolve({ id: 'new' }));
const prompt = vi.fn<() => Promise<string | null>>(() => Promise.resolve(null));
const tokensCss = readTokensCss();

vi.mock('../../dialogs', () => ({
    useDialog: () => ({ alert: () => Promise.resolve(), confirm: () => Promise.resolve(true), prompt: () => prompt() }),
}));

// jsdom has no scrollTo or scrollIntoView on elements; the synced-lyrics
// auto-scroll and the queue opening at the playing song call them.
Element.prototype.scrollTo = vi.fn();
Element.prototype.scrollIntoView = vi.fn();
HTMLCanvasElement.prototype.getContext = vi.fn(() => null) as unknown as HTMLCanvasElement['getContext'];

vi.mock('../../api/Collections/playlistService', () => ({
    playlistService: {
        getPlaylists: () => Promise.resolve([{ id: 'pl-1', name: 'Road Trip', mediaType: 'Music', itemCount: 4, posterUrls: [], backdropUrls: [] }]),
        getPlaylistsContainingItem: () => Promise.resolve([]),
        addToPlaylist: (...args: unknown[]) => addToPlaylist(...args),
        createPlaylistFromQueue: (name: string, ids: string[], serverId?: string) => createPlaylistFromQueue(name, ids, serverId),
        removeMediaFromPlaylist: () => Promise.resolve(),
    },
}));

vi.mock('../../api/Music/musicService', () => ({
    musicService: {
        getLikedTracks: () => Promise.resolve({ tracks: [] }),
        getTrackLyrics: (trackId: string, serverId?: string) => getTrackLyrics(trackId, serverId),
        getTrackInfo: (trackId: string, serverId?: string) => getTrackInfo(trackId, serverId),
        likeTrack: () => Promise.resolve(),
        unlikeTrack: () => Promise.resolve(),
        saveStation: () => Promise.resolve(),
    },
}));

const track: PlayableMedia = {
    id: 'carousel',
    title: 'Carousel',
    subtitle: 'blink-182 — Cheshire Cat',
    streamUrl: 'https://example.test/carousel.mp3',
    playbackContextType: 'Music',
};

const player = (overrides: Partial<PlayerContextType> = {}): PlayerContextType => ({
    currentMedia: track,
    isPlaying: true,
    isMinimized: true,
    volume: 0.8,
    sessionId: null,
    playMedia: vi.fn(),
    playQueue: vi.fn(),
    addToQueue: vi.fn(),
    playNext: vi.fn(),
    nextTrack: vi.fn(),
    previousTrack: vi.fn(),
    jumpToQueueIndex: vi.fn(),
    hasNext: true,
    hasPrevious: false,
    queue: [track],
    queueIndex: 0,
    isShuffled: false,
    toggleShuffle: vi.fn(),
    repeatMode: 'off',
    cycleRepeatMode: vi.fn(),
    togglePlayPause: vi.fn(),
    seek: vi.fn(),
    skipForward: vi.fn(),
    skipBackward: vi.fn(),
    setMinimized: vi.fn(),
    isFullscreen: true,
    toggleFullscreen: vi.fn(),
    setFullscreen: vi.fn(),
    closePlayer: vi.fn(),
    setVolume: vi.fn(),
    changeStreams: vi.fn(),
    videoRef: { current: null },
    radioSeed: null,
    radioLabel: null,
    startRadio: vi.fn(),
    getAudioAnalyser: () => null,
    playIfWanted: vi.fn(),
    holdPlayWish: vi.fn(),
    ...overrides,
});

const noSleepTimer: SleepTimerContextType = { sleepTimer: null, lastMinutes: 30, startSleepTimer: vi.fn(), cancelSleepTimer: vi.fn() };

const screenWith = (value: PlayerContextType, sleep: SleepTimerContextType = noSleepTimer) => (
    <MemoryRouter>
        <PlayerContext.Provider value={value}>
            <PlayerTimeContext.Provider value={{ currentTime: 30, duration: 191 }}>
                <SleepTimerContext.Provider value={sleep}>
                    <div data-vora-client="">
                        <NowPlayingFullscreen />
                    </div>
                </SleepTimerContext.Provider>
            </PlayerTimeContext.Provider>
        </PlayerContext.Provider>
    </MemoryRouter>
);

const renderScreen = (value: PlayerContextType, sleep: SleepTimerContextType = noSleepTimer) => render(screenWith(value, sleep));

describe('music now playing', () => {
    beforeEach(() => {
        getTrackLyrics.mockReset();
        getTrackInfo.mockResolvedValue(null);
        localStorage.clear();
    });

    it('renders nothing unless it is open for music', () => {
        getTrackLyrics.mockResolvedValue(null);
        const { container } = renderScreen(player({ isFullscreen: false }));

        expect(container.querySelector('header')).toBeNull();
    });

    it('takes focus from a search box when the mini bar opens it, so Space plays and pauses instead of typing', () => {
        getTrackLyrics.mockResolvedValue(null);
        const page = (value: PlayerContextType) => <><input aria-label="Search" />{screenWith(value)}</>;
        const { rerender } = render(page(player({ isFullscreen: false })));
        const search = screen.getByRole('textbox', { name: 'Search' });
        search.focus();

        rerender(page(player()));

        expect(screen.getByRole('button', { name: 'Pause' })).toHaveFocus();
        expect(search).not.toHaveFocus();
    });

    it('keeps the music transport and the seek bar', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player());

        expect(screen.getByRole('slider', { name: 'Playback position' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Previous' })).toBeDisabled();
        expect(screen.getByRole('button', { name: 'Next' })).toBeEnabled();
        expect(screen.getByRole('button', { name: 'Shuffle: off' })).toHaveAttribute('aria-pressed', 'false');
    });

    it('scrubs by the skip steps on Left and Right on the seek bar, and leaves Shift+arrows to the player keys', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);
        const bar = screen.getByRole('slider', { name: 'Playback position' });
        bar.focus();

        fireEvent.keyDown(bar, { key: 'ArrowRight' });
        fireEvent.keyDown(bar, { key: 'ArrowRight', repeat: true });
        expect(value.seek).not.toHaveBeenCalled();
        fireEvent.keyUp(bar, { key: 'ArrowRight' });
        expect(value.seek).toHaveBeenCalledTimes(1);
        expect(value.seek).toHaveBeenCalledWith(90);
        expect(bar).toHaveFocus();

        fireEvent.keyDown(bar, { key: 'ArrowRight', shiftKey: true });
        fireEvent.keyUp(bar, { key: 'ArrowRight', shiftKey: true });
        expect(value.skipForward).toHaveBeenCalledWith(30);
        expect(value.seek).toHaveBeenCalledTimes(1);
    });

    it('labels the panel toggles', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player());

        expect(screen.getByRole('button', { name: 'Queue' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Audio' })).toBeInTheDocument();
        expect(screen.getByRole('slider', { name: 'Volume' })).toBeInTheDocument();
    });

    it('shows the lyrics toggle once the track turns out to have lyrics', async () => {
        getTrackLyrics.mockResolvedValue({ plainLyrics: 'I talk to you every now and then', syncedLyrics: null, isSynced: false, providerName: 'LRClib', sourceUrl: null });
        renderScreen(player());

        expect(await screen.findByRole('button', { name: 'Lyrics' })).toHaveAttribute('aria-pressed', 'false');
    });

    it('has no lyrics toggle for a track without lyrics', async () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player());

        await waitFor(() => expect(getTrackLyrics).toHaveBeenCalled());
        expect(screen.queryByRole('button', { name: 'Lyrics' })).toBeNull();
    });

    it('opens the audio settings above the control bar', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player());

        fireEvent.click(screen.getByRole('button', { name: 'Audio' }));

        expect(document.getElementById('now-playing-audio-settings')).not.toBeNull();
    });

    it('fills every control on focus instead of a ring, with no inline colour in the way', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player());
        for (const name of ['Minimize', 'Stop and close player', 'Shuffle: off', 'Previous', 'Next', 'Repeat: off', 'Mute', 'Queue', 'Audio']) {
            const button = screen.getByRole('button', { name });
            expect([name, button.classList.contains('vora-focus-fill')]).toEqual([name, true]);
            expect([name, button.style.color]).toEqual([name, '']);
        }
        const play = screen.getByRole('button', { name: 'Pause' });
        expect(play).toHaveClass('vora-play-button');
        expect(play.style.background).toBe('');
    });

    it('fills its pills and the panel Close with the accent on focus, never a ring', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player());
        fireEvent.click(screen.getByRole('button', { name: 'Audio' }));

        for (const name of ['Queue', 'Audio']) {
            expect(screen.getByRole('button', { name })).toHaveClass('vora-pill', 'vora-focus-fill');
        }
        const close = within(document.getElementById('now-playing-audio-settings') as HTMLElement).getByRole('button', { name: /close/i });
        expect(close).toHaveClass('vora-focus-fill');
        expect(close.style.color).toBe('');
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible')).toEqual(['outline: none', 'background: var(--vora-focus-fill, var(--vora-accent-500))', 'border-color: var(--vora-focus-fill, var(--vora-accent-500))', 'color: var(--vora-focus-text, var(--vora-accent-contrast))']);
        expect(ruleComesAfter(tokensCss, '[data-vora-client] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible', '[data-vora-client] .vora-pill:not(:disabled):hover')).toBe(true);
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-play-button:not(:disabled):focus-visible')).toEqual(['outline: none', 'background: color-mix(in srgb, var(--vora-accent-500) 65%, var(--vora-text-primary))', 'scale: 1.1']);
    });

    it('closes the Audio panel on Escape or Close without minimizing, and gives focus back to the Audio pill', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);
        const pill = screen.getByRole('button', { name: 'Audio' });

        fireEvent.click(pill);
        const panel = screen.getByRole('dialog', { name: 'Audio settings' });
        fireEvent.keyDown(within(panel).getByRole('button', { name: '15m, 15 minutes' }), { key: 'Escape' });
        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(value.setFullscreen).not.toHaveBeenCalled();
        expect(pill).toHaveFocus();

        fireEvent.click(pill);
        fireEvent.click(within(screen.getByRole('dialog', { name: 'Audio settings' })).getByRole('button', { name: 'Close' }));
        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(pill).toHaveFocus();

        fireEvent.click(pill);
        expect(screen.getByRole('dialog', { name: 'Audio settings' })).toContainElement(document.activeElement as HTMLElement);
        pill.focus();
        fireEvent.keyDown(pill, { key: 'Escape' });
        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(pill).toHaveFocus();
        expect(value.setFullscreen).not.toHaveBeenCalled();
    });

    it.each([
        ['Audio quality select', 'select', 0],
        ['crossfade slider', 'input[type="range"]', 0],
        ['EQ preset select', 'select', 1],
    ])('closes only the Audio panel on Escape from its %s', (_name, selector, index) => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);
        const pill = screen.getByRole('button', { name: 'Audio' });
        fireEvent.click(pill);
        const control = screen.getByRole('dialog', { name: 'Audio settings' }).querySelectorAll<HTMLElement>(selector)[index];
        control.focus();

        fireEvent.keyDown(control, { key: 'Escape' });

        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(value.setFullscreen).not.toHaveBeenCalled();
        expect(pill).toHaveFocus();
    });

    it('starts a sleep timer from the audio settings, with the last pick lit and focused', () => {
        getTrackLyrics.mockResolvedValue(null);
        const startSleepTimer = vi.fn();
        renderScreen(player(), { sleepTimer: null, lastMinutes: 45, startSleepTimer, cancelSleepTimer: vi.fn() });
        expect(screen.queryByRole('button', { name: /Sleep in/ })).toBeNull();
        fireEvent.click(screen.getByRole('button', { name: 'Audio' }));

        const picker = screen.getByRole('group', { name: 'Sleep timer' });
        const help = within(picker).getByText('Stop playback after the picked duration.');
        const buttons = within(picker).getAllByRole('button');
        expect(help.compareDocumentPosition(buttons[0]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(buttons.map(visibleText)).toEqual(['5m', '15m', '30m', '45m', '60m', '90m', 'End of current track']);
        expect(buttons.filter(button => button.dataset.active === 'true').map(visibleText)).toEqual(['45m']);
        expect(within(picker).getByRole('button', { name: '45m, 45 minutes, last used' })).toBe(buttons.find(button => button.dataset.active === 'true'));
        expect(within(picker).getByRole('button', { name: '45m, 45 minutes, last used' })).toHaveFocus();
        expect(buttons.every(button => button.classList.contains('vora-focus-fill'))).toBe(true);

        fireEvent.click(within(picker).getByRole('button', { name: '30m, 30 minutes' }));
        fireEvent.click(within(picker).getByRole('button', { name: 'End of current track' }));
        expect(startSleepTimer.mock.calls).toEqual([[30], ['endOfTrack']]);
    });

    describe('a running sleep timer', () => {
        beforeEach(() => { vi.useFakeTimers(); });
        afterEach(() => { vi.useRealTimers(); });

        const running = (cancelSleepTimer = vi.fn()): SleepTimerContextType => ({
            sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() + 11.5 * 60_000 },
            lastMinutes: 30,
            startSleepTimer: vi.fn(),
            cancelSleepTimer,
        });

        it('shows a moon chip in the header that counts down every second', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player(), running());

            const chip = screen.getByRole('button', { name: 'Sleep in 11:30' });
            expect(chip.closest('header')).not.toBeNull();
            expect(chip).toHaveClass('vora-pill', 'vora-focus-fill');

            act(() => { vi.advanceTimersByTime(1000); });
            expect(chip).toHaveTextContent('Sleep in 11:29');
            act(() => { vi.advanceTimersByTime(60_000); });
            expect(chip).toHaveTextContent('Sleep in 10:29');
        });

        it('opens the audio settings from the chip with focus on Cancel, and Cancel turns it off', () => {
            getTrackLyrics.mockResolvedValue(null);
            const cancelSleepTimer = vi.fn();
            renderScreen(player(), running(cancelSleepTimer));

            fireEvent.click(screen.getByRole('button', { name: 'Sleep in 11:30' }));

            const picker = screen.getByRole('group', { name: 'Sleep timer' });
            expect(within(picker).getByText('Sleep in 11:30')).toBeInTheDocument();
            expect(within(picker).queryByRole('button', { name: /^30m, 30 minutes/ })).toBeNull();
            const cancel = within(picker).getByRole('button', { name: 'Cancel the sleep timer' });
            expect(cancel).toHaveFocus();

            fireEvent.click(cancel);
            expect(cancelSleepTimer).toHaveBeenCalledTimes(1);
        });

        it('reads End of track on the chip and After current track in the panel', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player(), { ...running(), sleepTimer: { kind: 'endOfTrack' } });

            fireEvent.click(screen.getByRole('button', { name: 'Sleep timer End of track' }));
            expect(within(screen.getByRole('group', { name: 'Sleep timer' })).getByText('After current track')).toBeInTheDocument();
        });

        it('says the chip opens the Audio settings dialog it points at', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player(), running());

            const chip = screen.getByRole('button', { name: 'Sleep in 11:30' });
            const audio = screen.getByRole('button', { name: 'Audio' });
            expect([chip.getAttribute('aria-haspopup'), audio.getAttribute('aria-haspopup')]).toEqual(['dialog', 'dialog']);
            expect([chip.getAttribute('aria-expanded'), audio.getAttribute('aria-expanded')]).toEqual(['false', 'false']);
            expect(audio).not.toHaveAttribute('aria-pressed');
            fireEvent.click(chip);
            expect(chip).toHaveAttribute('aria-controls', screen.getByRole('dialog', { name: 'Audio settings' }).id);
            expect(chip.getAttribute('aria-controls')).not.toBe('');
            expect([chip.getAttribute('aria-expanded'), audio.getAttribute('aria-expanded')]).toEqual(['true', 'true']);

            fireEvent.click(audio);
            expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
            expect([chip.getAttribute('aria-expanded'), audio.getAttribute('aria-expanded')]).toEqual(['false', 'false']);
        });

        it('keeps its words on a phone, as the other apps do', () => {
            getTrackLyrics.mockResolvedValue(null);
            const { rerender } = renderScreen(player(), running());

            const chip = screen.getByRole('button', { name: 'Sleep in 11:30' });
            expect(visibleText(chip)).toBe('Sleep in 11:30');
            expect(chip.querySelector('.max-md\\:sr-only')).toBeNull();
            expect(chip).toHaveClass('shrink-0', 'max-w-full', 'overflow-hidden');
            expect(chip.querySelector('svg')).toHaveClass('shrink-0');
            expect(chip.closest('header')).toHaveClass('grid-cols-3', 'max-md:grid-cols-[1fr_auto_1fr]');

            rerender(screenWith(player(), { ...running(), sleepTimer: { kind: 'endOfTrack' } }));
            const endOfTrack = screen.getByRole('button', { name: 'Sleep timer End of track' });
            expect(visibleText(endOfTrack)).toBe('End of track');
            expect(endOfTrack.querySelector('.max-md\\:sr-only')).toBeNull();
        });

        it('drops whole seconds as the other apps do, 0:00 in the last one', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player(), { ...running(), sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() + 1500 } });

            const chip = screen.getByRole('button', { name: 'Sleep in 0:01' });
            act(() => { vi.advanceTimersByTime(600); });
            expect(chip).toHaveTextContent('Sleep in 0:00');
        });

        it('hands focus to the play button when the chip goes away while it has focus, so a remote still has somewhere to be', () => {
            getTrackLyrics.mockResolvedValue(null);
            const { rerender } = renderScreen(player(), running());
            const chip = screen.getByRole('button', { name: 'Sleep in 11:30' });
            chip.focus();

            rerender(screenWith(player(), noSleepTimer));
            expect(screen.queryByRole('button', { name: /Sleep in/ })).toBeNull();
            expect(screen.getByRole('button', { name: /^(Play|Pause)$/ })).toHaveFocus();
        });

        it('leaves focus alone when the chip goes away without it', () => {
            getTrackLyrics.mockResolvedValue(null);
            const { rerender } = renderScreen(player(), running());
            const shuffle = screen.getByRole('button', { name: /Shuffle/ });
            shuffle.focus();

            rerender(screenWith(player(), noSleepTimer));
            expect(shuffle).toHaveFocus();
        });

        it('gives focus back to the chip when the panel it opened closes, and to the Audio pill when the pill opened it', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player(), running());

            const chip = screen.getByRole('button', { name: 'Sleep in 11:30' });
            chip.focus();
            fireEvent.click(chip);
            const cancel = screen.getByRole('button', { name: 'Cancel the sleep timer' });
            expect(cancel).toHaveFocus();
            fireEvent.keyDown(cancel, { key: 'Escape' });
            expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
            expect(chip).toHaveFocus();

            const pill = screen.getByRole('button', { name: 'Audio' });
            pill.focus();
            fireEvent.click(pill);
            fireEvent.click(within(screen.getByRole('dialog', { name: 'Audio settings' })).getByRole('button', { name: 'Close' }));
            expect(pill).toHaveFocus();
        });

        it('reads Sleep in 0:00 through the fade, as the other apps do', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player(), { ...running(), sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() - 4000 } });

            const chip = screen.getByRole('button', { name: 'Sleep in 0:00' });
            expect(chip).not.toHaveTextContent('Stopping');
            fireEvent.click(chip);
            expect(within(screen.getByRole('group', { name: 'Sleep timer' })).getByText('Sleep in 0:00')).toBeInTheDocument();
        });
    });

    it('minimizes on Escape', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);

        fireEvent.keyDown(window, { key: 'Escape' });

        expect(value.setFullscreen).toHaveBeenCalledWith(false);
    });

    it('leaves Escape to a dialog open over the screen', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);
        const modal = document.createElement('div');
        modal.setAttribute('aria-modal', 'true');
        modal.setAttribute('data-vora-over-player', '');
        document.body.appendChild(modal);

        fireEvent.keyDown(window, { key: 'Escape' });
        modal.remove();

        expect(value.setFullscreen).not.toHaveBeenCalled();
    });

    it('minimizes on Escape and keeps Space over a page dialog left under the screen', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);
        const modal = document.createElement('div');
        modal.setAttribute('aria-modal', 'true');
        document.body.appendChild(modal);

        fireEvent.keyDown(window, { key: ' ' });
        fireEvent.keyDown(window, { key: 'Escape' });
        modal.remove();

        expect(value.togglePlayPause).toHaveBeenCalledTimes(1);
        expect(value.setFullscreen).toHaveBeenCalledWith(false);
    });

    it('plays and pauses on Space', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);

        fireEvent.keyDown(window, { key: ' ' });

        expect(value.togglePlayPause).toHaveBeenCalledTimes(1);
        expect(screen.getByTestId('player-key-indicator')).toHaveTextContent('Paused');
    });

    it('seeks and changes the volume with Shift and the arrows', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player({ volume: 0.8 });
        renderScreen(value);

        fireEvent.keyDown(window, { key: 'ArrowRight', shiftKey: true });
        fireEvent.keyDown(window, { key: 'ArrowLeft', shiftKey: true });
        fireEvent.keyDown(window, { key: 'ArrowUp', shiftKey: true });

        expect(value.skipForward).toHaveBeenCalledWith(30);
        expect(value.skipBackward).toHaveBeenCalledWith(10);
        expect(value.setVolume).toHaveBeenCalledWith(0.85);
    });

    it('leaves the plain arrows to moving between the buttons, for a TV remote', () => {
        getTrackLyrics.mockResolvedValue(null);
        const value = player();
        renderScreen(value);

        fireEvent.keyDown(window, { key: 'ArrowRight' });
        fireEvent.keyDown(window, { key: 'ArrowUp' });

        expect(value.skipForward).not.toHaveBeenCalled();
        expect(value.setVolume).not.toHaveBeenCalled();
    });

    it('offers to save a radio as a station', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player({ radioSeed: { seedKind: 'Artist', seedArtistId: 'blink' }, radioLabel: 'blink-182 Radio' }));

        expect(screen.getByText('blink-182 Radio')).toBeInTheDocument();
        const save = screen.getByRole('button', { name: /Save station/ });
        expect(save).toHaveClass('max-md:shrink-0', 'max-md:px-0!');
        expect(save).not.toHaveClass('shrink-0', 'whitespace-nowrap');
        expect(within(save).getByText('Save station')).toHaveClass('max-md:sr-only');
        expect(screen.getByRole('button', { name: 'Audio' })).not.toHaveClass('max-md:px-0!');

        fireEvent.click(save);
        for (const name of ['Cancel', 'Save']) expect(screen.getByRole('button', { name })).toHaveClass('vora-focus-fill');
        expect(screen.getByRole('button', { name: 'Save' })).toHaveClass('vora-button-primary');
        const deeperFill = ['background: var(--vora-focus-fill, color-mix(in srgb, var(--vora-accent-500) 65%, var(--vora-text-primary)))', 'border-color: var(--vora-focus-fill, color-mix(in srgb, var(--vora-accent-500) 65%, var(--vora-text-primary)))'];
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-button-primary.vora-focus-fill:not(:disabled):focus-visible')).toEqual(deeperFill);
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-focus-fill[data-filled="true"]:not(:disabled):focus-visible')).toEqual(deeperFill);
        expect(ruleComesAfter(tokensCss, '[data-vora-client] .vora-button-primary.vora-focus-fill:not(:disabled):focus-visible', '[data-vora-client] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible')).toBe(true);
    });

    it('offers the current track to a playlist, the way the album menu does', async () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player());

        fireEvent.click(screen.getByRole('button', { name: 'Playlist' }));

        expect(await screen.findByText('Road Trip')).toBeInTheDocument();
        fireEvent.click(screen.getByText('Road Trip'));
        await waitFor(() => expect(addToPlaylist).toHaveBeenCalledWith('pl-1', 'carousel', undefined));
    });

    it('has no playlist button while a radio station is playing', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player({ radioSeed: { seedKind: 'Artist', seedArtistId: 'a1' }, radioLabel: 'blink-182 radio' }));

        expect(screen.queryByRole('button', { name: 'Playlist' })).toBeNull();
    });

    // Plain lyrics have no timings. Scrolling them in proportion to the song
    // read as broken sync and locked out manual scrolling, so they are a plain
    // block of text the listener moves through themselves.
    it('shows plain lyrics as text the listener scrolls, not as fake sync', async () => {
        getTrackLyrics.mockResolvedValue({ plainLyrics: `[Chorus]
Line one
Line two`, syncedLyrics: null, isSynced: false, providerName: 'Genius', sourceUrl: null });
        renderScreen(player());

        fireEvent.click(await screen.findByRole('button', { name: 'Lyrics' }));

        const panel = await screen.findByTestId('lyrics-panel');
        expect(panel.className).toContain('overflow-y-auto');
        expect(panel.className).not.toContain('overflow-hidden');
        // Scrollable by keyboard as well as by pointer.
        expect(panel).toHaveAttribute('tabindex', '0');
    });

    it('says plainly when lyrics are not synced', async () => {
        getTrackLyrics.mockResolvedValue({ plainLyrics: 'Line one', syncedLyrics: null, isSynced: false, providerName: 'Genius', sourceUrl: null });
        renderScreen(player());

        fireEvent.click(await screen.findByRole('button', { name: 'Lyrics' }));

        expect(await screen.findByText('Not synced to this recording')).toBeInTheDocument();
    });

    it('does not label synced lyrics as unsynced', async () => {
        getTrackLyrics.mockResolvedValue({ plainLyrics: null, syncedLyrics: `[00:10.00]Line one`, isSynced: true, providerName: 'LRClib', sourceUrl: null });
        renderScreen(player());

        fireEvent.click(await screen.findByRole('button', { name: 'Lyrics' }));

        await screen.findByText('Line one');
        expect(screen.queryByText('Not synced to this recording')).toBeNull();
    });

    it('keeps synced lyrics scrollable so a line can be clicked', async () => {
        getTrackLyrics.mockResolvedValue({ plainLyrics: null, syncedLyrics: `[00:10.00]Line one
[00:20.00]Line two`, isSynced: true, providerName: 'LRClib', sourceUrl: null });
        renderScreen(player());

        fireEvent.click(await screen.findByRole('button', { name: 'Lyrics' }));

        const panel = await screen.findByTestId('lyrics-panel');
        expect(panel.className).toContain('overflow-y-auto');
    });

    it('saves the songs in the queue as a playlist, in queue order', async () => {
        getTrackLyrics.mockResolvedValue(null);
        prompt.mockResolvedValueOnce('Saturday queue');
        const next: PlayableMedia = { ...track, id: 'all-the-small-things', title: 'All the Small Things' };
        const podcast: PlayableMedia = { ...track, id: 'episode', title: 'An episode', playbackContextType: 'Podcast' };
        renderScreen(player({ queue: [track, next, podcast] }));

        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));
        fireEvent.click(screen.getByRole('button', { name: 'Save as playlist' }));

        await waitFor(() => expect(createPlaylistFromQueue).toHaveBeenCalledWith('Saturday queue', ['carousel', 'all-the-small-things'], undefined));
    });

    it('marks the song playing in the queue with the small equalizer', () => {
        getTrackLyrics.mockResolvedValue(null);
        const next: PlayableMedia = { ...track, id: 'all-the-small-things', title: 'All the Small Things' };
        renderScreen(player({ queue: [next, track], queueIndex: 1 }));

        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));

        const current = screen.getByRole('button', { name: /Carousel/ });
        expect(within(current).getByRole('img', { name: 'Playing' })).toBeInTheDocument();
        const other = screen.getByRole('button', { name: /All the Small Things/ });
        expect(within(other).queryByRole('img')).not.toBeInTheDocument();
    });

    it('scrolls the queue to the playing song and focuses it each time it opens', () => {
        getTrackLyrics.mockResolvedValue(null);
        const scrollIntoView = vi.mocked(Element.prototype.scrollIntoView);
        scrollIntoView.mockClear();
        const others = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        renderScreen(player({ queue: [...others, track], queueIndex: 30 }));

        const queueButton = screen.getByRole('button', { name: 'Queue' });
        expect([queueButton.getAttribute('aria-expanded'), queueButton.hasAttribute('aria-pressed'), queueButton.hasAttribute('aria-haspopup')]).toEqual(['false', false, false]);
        fireEvent.click(queueButton);
        expect(queueButton).toHaveAttribute('aria-expanded', 'true');
        expect(queueButton).toHaveAttribute('aria-controls', screen.getByRole('complementary', { name: 'Queue' }).id);
        const playing = screen.getByRole('button', { name: /Carousel/ });
        expect(playing).toHaveAttribute('aria-current', 'true');
        expect(scrollIntoView).toHaveBeenCalledTimes(1);
        expect(scrollIntoView).toHaveBeenCalledWith({ block: 'center' });
        expect(scrollIntoView.mock.contexts[0]).toBe(playing);
        expect(playing).toHaveFocus();

        fireEvent.click(queueButton);
        fireEvent.click(queueButton);
        expect(scrollIntoView).toHaveBeenCalledTimes(2);
        expect(scrollIntoView.mock.contexts[1]).toBe(screen.getByRole('button', { name: /Carousel/ }));
        expect(screen.getByRole('button', { name: /Carousel/ })).toHaveFocus();
    });

    it('keeps the playing song in the middle of the open queue as the songs move on', () => {
        getTrackLyrics.mockResolvedValue(null);
        const scrollIntoView = vi.mocked(Element.prototype.scrollIntoView);
        const songs = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        const { rerender } = renderScreen(player({ queue: songs, queueIndex: 10 }));
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));
        scrollIntoView.mockClear();

        rerender(screenWith(player({ queue: songs, queueIndex: 11 })));

        const next = screen.getByRole('button', { name: /^Song 11\b/ });
        expect(scrollIntoView).toHaveBeenCalledTimes(1);
        expect(scrollIntoView.mock.contexts[0]).toBe(next);
        expect(scrollIntoView.mock.calls[0][0]).toMatchObject({ block: 'center' });
        expect(next).toHaveFocus();
    });

    it('leaves focus where it is when the songs move on and focus is outside the queue', () => {
        getTrackLyrics.mockResolvedValue(null);
        const songs = Array.from({ length: 5 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        const { rerender } = renderScreen(player({ queue: songs, queueIndex: 1 }));
        const queueButton = screen.getByRole('button', { name: 'Queue' });
        fireEvent.click(queueButton);
        queueButton.focus();

        rerender(screenWith(player({ queue: songs, queueIndex: 2 })));

        expect(queueButton).toHaveFocus();
    });

    it('leaves focus on another song in the queue when the songs move on', () => {
        getTrackLyrics.mockResolvedValue(null);
        const scrollIntoView = vi.mocked(Element.prototype.scrollIntoView);
        const songs = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        const { rerender } = renderScreen(player({ queue: songs, queueIndex: 10 }));
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));
        const picking = screen.getByRole('button', { name: /^Song 20\b/ });
        picking.focus();
        scrollIntoView.mockClear();

        rerender(screenWith(player({ queue: songs, queueIndex: 11 })));

        expect(picking).toHaveFocus();
        expect(scrollIntoView).toHaveBeenCalledTimes(1);
        expect(scrollIntoView.mock.contexts[0]).toBe(screen.getByRole('button', { name: /^Song 11\b/ }));
    });

    it('stays where the listener scrolled when the songs move on', () => {
        getTrackLyrics.mockResolvedValue(null);
        const scrollIntoView = vi.mocked(Element.prototype.scrollIntoView);
        const songs = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        const { rerender } = renderScreen(player({ queue: songs, queueIndex: 10 }));
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));
        const finished = screen.getByRole('button', { name: /^Song 10\b/ });
        vi.spyOn(finished, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, -400, 300, 40));
        screen.getByRole('button', { name: 'Queue' }).focus();
        scrollIntoView.mockClear();

        rerender(screenWith(player({ queue: songs, queueIndex: 11 })));

        expect(scrollIntoView).not.toHaveBeenCalled();
    });

    it('moves focus with the song even when the listener scrolled away', () => {
        getTrackLyrics.mockResolvedValue(null);
        const scrollIntoView = vi.mocked(Element.prototype.scrollIntoView);
        const songs = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        const { rerender } = renderScreen(player({ queue: songs, queueIndex: 10 }));
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));
        const finished = screen.getByRole('button', { name: /^Song 10\b/ });
        expect(finished).toHaveFocus();
        vi.spyOn(finished, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 900, 300, 40));
        scrollIntoView.mockClear();

        rerender(screenWith(player({ queue: songs, queueIndex: 11 })));

        expect(screen.getByRole('button', { name: /^Song 11\b/ })).toHaveFocus();
        expect(scrollIntoView).not.toHaveBeenCalled();
    });

    it('does not scroll when the queue changes around the song still playing', () => {
        getTrackLyrics.mockResolvedValue(null);
        const scrollIntoView = vi.mocked(Element.prototype.scrollIntoView);
        const songs = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        const { rerender } = renderScreen(player({ queue: songs, queueIndex: 10 }));
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));
        scrollIntoView.mockClear();

        rerender(screenWith(player({ queue: songs.filter((_, i) => i !== 3), queueIndex: 9 })));
        rerender(screenWith(player({ queue: songs.filter((_, i) => i !== 3).map(song => ({ ...song })), queueIndex: 9 })));

        expect(scrollIntoView).not.toHaveBeenCalled();
    });

    it('scrolls to the new song when a new queue starts at the same place', () => {
        getTrackLyrics.mockResolvedValue(null);
        const scrollIntoView = vi.mocked(Element.prototype.scrollIntoView);
        const songs = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `song-${i}`, title: `Song ${i}` }));
        const album = Array.from({ length: 30 }, (_, i): PlayableMedia => ({ ...track, id: `album-${i}`, title: `Album song ${i}` }));
        const { rerender } = renderScreen(player({ queue: songs, queueIndex: 10 }));
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));
        scrollIntoView.mockClear();

        rerender(screenWith(player({ queue: album, queueIndex: 10 })));

        expect(scrollIntoView).toHaveBeenCalledTimes(1);
        expect(scrollIntoView.mock.contexts[0]).toBe(screen.getByRole('button', { name: /^Album song 10\b/ }));
    });

    it('pauses and plays from the playing song in the queue rather than starting it again', () => {
        getTrackLyrics.mockResolvedValue(null);
        const next: PlayableMedia = { ...track, id: 'all-the-small-things', title: 'All the Small Things' };
        const value = player({ queue: [track, next], queueIndex: 0 });
        renderScreen(value);
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));

        fireEvent.click(screen.getByRole('button', { name: /Carousel/ }));
        expect(value.togglePlayPause).toHaveBeenCalledTimes(1);
        expect(value.jumpToQueueIndex).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: /All the Small Things/ }));
        expect(value.jumpToQueueIndex).toHaveBeenCalledWith(1);
        expect(value.togglePlayPause).toHaveBeenCalledTimes(1);
    });

    it('draws the queue rows with the queue row style, the playing one marked current', () => {
        getTrackLyrics.mockResolvedValue(null);
        const next: PlayableMedia = { ...track, id: 'all-the-small-things', title: 'All the Small Things' };
        renderScreen(player({ queue: [track, next], queueIndex: 0 }));
        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));

        const playing = screen.getByRole('button', { name: /Carousel/ });
        const other = screen.getByRole('button', { name: /All the Small Things/ });
        expect(playing).toHaveClass('vora-queue-row');
        expect(other).toHaveClass('vora-queue-row');
        expect(other).not.toHaveAttribute('aria-current');
        expect(playing).not.toHaveAttribute('style');
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-queue-row:focus-visible')).toEqual(['outline: none', 'background: var(--vora-accent-500)', 'border-color: var(--vora-accent-500)', 'color: var(--vora-accent-contrast)']);
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-queue-row:focus-visible .vora-playing-bars > span')).toEqual(['background: var(--vora-accent-contrast)']);
        expect(ruleComesAfter(tokensCss, '[data-vora-client] .vora-queue-row:focus-visible', '[data-vora-client] .vora-queue-row[aria-current="true"]')).toBe(true);
    });

    it('stills the queue equalizer while the song is paused', () => {
        getTrackLyrics.mockResolvedValue(null);
        renderScreen(player({ isPlaying: false }));

        fireEvent.click(screen.getByRole('button', { name: 'Queue' }));

        expect(screen.getByRole('img', { name: 'Paused' })).toBeInTheDocument();
    });

    it("shows the song's quality and how it feels under the artwork", async () => {
        getTrackLyrics.mockResolvedValue(null);
        getTrackInfo.mockResolvedValue({
            id: track.id,
            quality: { format: 'FLAC', sampleRate: 96000, bitrate: null, lossless: true, hiRes: true, label: 'Hi-Res · FLAC 96 kHz' },
            moods: ['euphoric', 'upbeat'],
            energy: 'High',
            themes: [],
            goodFor: ['party'],
            isInstrumental: false,
        });
        renderScreen(player());

        const info = await screen.findByTestId('now-playing-track-info');
        expect(info).toHaveTextContent('Hi-Res · FLAC 96 kHz');
        expect(info).toHaveTextContent('Euphoric · Upbeat · High energy');
        expect(getTrackInfo).toHaveBeenCalledWith(track.id, undefined);
    });

    describe('lyrics and synth stay as the listener left them', () => {
        const withLyrics: LyricsVM = { plainLyrics: 'I talk to you every now and then', syncedLyrics: null, isSynced: false, providerName: 'LRClib', sourceUrl: null };

        it('remembers lyrics turned on after the screen closes and opens again', async () => {
            getTrackLyrics.mockResolvedValue(withLyrics);
            const first = renderScreen(player());

            fireEvent.click(await screen.findByRole('button', { name: 'Lyrics' }));
            expect(await screen.findByTestId('lyrics-panel')).toBeInTheDocument();
            expect(localStorage.getItem('now_playing_lyrics')).toBe('true');
            first.unmount();

            renderScreen(player());

            expect(await screen.findByTestId('lyrics-panel')).toBeInTheDocument();
            expect(screen.getByRole('button', { name: 'Lyrics' })).toHaveAttribute('aria-pressed', 'true');
        });

        it('remembers lyrics turned off too', async () => {
            localStorage.setItem('now_playing_lyrics', 'true');
            getTrackLyrics.mockResolvedValue(withLyrics);
            renderScreen(player());

            fireEvent.click(await screen.findByRole('button', { name: 'Lyrics' }));

            await waitFor(() => expect(screen.queryByTestId('lyrics-panel')).not.toBeInTheDocument());
            expect(localStorage.getItem('now_playing_lyrics')).toBe('false');
        });

        it('turns the synth on and keeps it on', async () => {
            getTrackLyrics.mockResolvedValue(null);
            const first = renderScreen(player());

            fireEvent.click(screen.getByRole('button', { name: 'Synth' }));

            expect(screen.getByTestId('synth-panel')).toBeInTheDocument();
            expect(screen.getByRole('img', { name: 'Music visualizer' })).toBeInTheDocument();
            expect(localStorage.getItem('now_playing_synth')).toBe('true');
            first.unmount();

            renderScreen(player());
            expect(screen.getByTestId('synth-panel')).toBeInTheDocument();
        });

        it('puts the lyrics in a smaller panel under the synth when both are on', async () => {
            localStorage.setItem('now_playing_lyrics', 'true');
            localStorage.setItem('now_playing_synth', 'true');
            getTrackLyrics.mockResolvedValue(withLyrics);
            renderScreen(player());

            const lyrics = await screen.findByTestId('lyrics-panel');
            const synth = screen.getByTestId('synth-panel');

            expect(synth.compareDocumentPosition(lyrics) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
            expect(synth.className).toContain('flex-[3]');
            expect(lyrics.className).toContain('flex-[2]');
        });
    });

    describe('song details beside the cover while a panel is open', () => {
        const info: TrackInfoVM = {
            id: track.id,
            quality: { format: 'FLAC', sampleRate: 96000, bitrate: null, lossless: true, hiRes: true, label: 'Hi-Res · FLAC 96 kHz' },
            moods: ['upbeat'],
            energy: 'High',
            themes: [],
            goodFor: [],
            isInstrumental: false,
        };
        const withLyrics: LyricsVM = { plainLyrics: 'Line one', syncedLyrics: null, isSynced: false, providerName: 'LRClib', sourceUrl: null };

        it('keeps the quality and mood on screen with lyrics and the synth both on', async () => {
            localStorage.setItem('now_playing_lyrics', 'true');
            localStorage.setItem('now_playing_synth', 'true');
            getTrackLyrics.mockResolvedValue(withLyrics);
            getTrackInfo.mockResolvedValue(info);
            renderScreen(player({ currentMedia: { ...track, posterUrl: 'https://example.test/cover.jpg' } }));

            const bar = await screen.findByTestId('now-playing-song-bar');
            expect(bar).toHaveTextContent('Carousel');
            expect(await screen.findByTestId('now-playing-track-info')).toHaveTextContent('Hi-Res · FLAC 96 kHz');
            expect(screen.getByTestId('now-playing-track-info')).toHaveTextContent('Upbeat · High energy');
            expect(bar.querySelector('img')).toHaveAttribute('alt', 'Carousel');
        });

        it('leaves the cover to the ring when the ring style is on', async () => {
            localStorage.setItem('now_playing_synth', 'true');
            localStorage.setItem('now_playing_synth_style', 'ring');
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player({ currentMedia: { ...track, posterUrl: 'https://example.test/cover.jpg' } }));

            const bar = await screen.findByTestId('now-playing-song-bar');
            expect(bar.querySelector('img')).toBeNull();
            expect(screen.getByTestId('synth-visualizer')).toHaveAttribute('data-synth-style', 'ring');
        });

        it('shows the big cover again with both panels closed', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player());

            expect(screen.queryByTestId('now-playing-song-bar')).not.toBeInTheDocument();
        });
    });

    describe('synth style menu', () => {
        it('picks a style, turns the synth on and remembers the choice', async () => {
            getTrackLyrics.mockResolvedValue(null);
            const first = renderScreen(player());

            fireEvent.click(screen.getByRole('button', { name: 'Synth style' }));
            fireEvent.click(within(screen.getByRole('dialog', { name: 'Synth style' })).getByRole('button', { name: /Waves/ }));

            expect(screen.getByTestId('synth-visualizer')).toHaveAttribute('data-synth-style', 'waves');
            expect(localStorage.getItem('now_playing_synth_style')).toBe('waves');
            expect(localStorage.getItem('now_playing_synth')).toBe('true');
            first.unmount();

            renderScreen(player());
            expect(screen.getByTestId('synth-visualizer')).toHaveAttribute('data-synth-style', 'waves');
        });

        it('remembers the colour choice', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player());

            fireEvent.click(screen.getByRole('button', { name: 'Synth style' }));
            const menu = screen.getByRole('dialog', { name: 'Synth style' });
            expect(within(menu).getByRole('button', { name: 'From album art' })).toHaveAttribute('aria-pressed', 'true');
            fireEvent.click(within(menu).getByRole('button', { name: 'Theme accent' }));

            expect(localStorage.getItem('now_playing_synth_colors')).toBe('theme');
            expect(within(menu).getByRole('button', { name: 'Theme accent' })).toHaveAttribute('aria-pressed', 'true');
        });

        it('closes on Escape without minimizing the player', () => {
            getTrackLyrics.mockResolvedValue(null);
            const value = player();
            renderScreen(value);

            fireEvent.click(screen.getByRole('button', { name: 'Synth style' }));
            const menu = screen.getByRole('dialog', { name: 'Synth style' });
            fireEvent.keyDown(within(menu).getByRole('button', { name: /Bars/ }), { key: 'Escape' });

            expect(screen.queryByRole('dialog', { name: 'Synth style' })).not.toBeInTheDocument();
            expect(value.setFullscreen).not.toHaveBeenCalled();
            expect(screen.getByRole('button', { name: 'Synth style' })).toHaveFocus();
        });

        it('closes when the audio settings open', () => {
            getTrackLyrics.mockResolvedValue(null);
            renderScreen(player());

            fireEvent.click(screen.getByRole('button', { name: 'Synth style' }));
            fireEvent.click(screen.getByRole('button', { name: 'Audio' }));

            expect(screen.queryByRole('dialog', { name: 'Synth style' })).not.toBeInTheDocument();
        });
    });
});
