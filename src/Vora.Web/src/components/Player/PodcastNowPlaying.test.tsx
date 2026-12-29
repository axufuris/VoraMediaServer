import { afterEach, describe, it, expect, vi } from 'vitest';
import { act, fireEvent, render, screen, within } from '@testing-library/react';
import { StorageKeys } from '../../utils/storageKeys';
import { announcePlaybackPrefsChanged } from '../../utils/playbackPrefsEvents';
import PodcastNowPlaying from './PodcastNowPlaying';
import type { PlayableMedia } from '../../contexts/usePlayer';
import { SleepTimerContext, type SleepTimerContextType } from '../../contexts/useSleepTimer';

const visibleText = (element: HTMLElement) => Array.from(element.childNodes)
    .filter(node => !(node instanceof HTMLElement && node.classList.contains('sr-only')))
    .map(node => node.textContent)
    .join('');

const noSleepTimer: SleepTimerContextType = { sleepTimer: null, lastMinutes: 30, startSleepTimer: vi.fn(), cancelSleepTimer: vi.fn() };

const episode: PlayableMedia = {
    id: 'sodder',
    title: 'UPDATE: The Sodder Children',
    subtitle: 'Crime Junkie',
    streamUrl: 'https://example.test/sodder.mp3',
    playbackContextType: 'Podcast',
};

const renderPodcast = (overrides: Partial<Parameters<typeof PodcastNowPlaying>[0]> = {}, sleep: SleepTimerContextType = noSleepTimer) => {
    const props = {
        episode,
        isPlaying: true,
        currentTime: 64,
        duration: 1862,
        volume: 0.8,
        onVolumeChange: vi.fn(),
        onTogglePlay: vi.fn(),
        onSeek: vi.fn(),
        onSkipBack: vi.fn(),
        onSkipForward: vi.fn(),
        onMinimize: vi.fn(),
        onClose: vi.fn(),
        ...overrides,
    };
    render(<SleepTimerContext.Provider value={sleep}><div data-vora-client=""><PodcastNowPlaying {...props} /></div></SleepTimerContext.Provider>);
    return props;
};

describe('podcast now playing', () => {
    afterEach(() => {
        localStorage.clear();
        vi.restoreAllMocks();
    });

    it('fills every control on focus instead of a ring, with no inline colour in the way', () => {
        renderPodcast();
        for (const name of ['Minimize', 'Stop and close player', 'Back 10 seconds', 'Forward 30 seconds', 'Mute', 'Audio']) {
            const button = screen.getByRole('button', { name });
            expect([name, button.classList.contains('vora-focus-fill')]).toEqual([name, true]);
            expect([name, button.style.color]).toEqual([name, '']);
        }
        const play = screen.getByRole('button', { name: 'Pause' });
        expect(play).toHaveClass('vora-play-button');
        expect(play.style.background).toBe('');
    });

    it('shows the episode and its show', () => {
        renderPodcast();

        expect(screen.getByRole('heading', { name: 'UPDATE: The Sodder Children' })).toBeInTheDocument();
        expect(screen.getByText('Crime Junkie')).toBeInTheDocument();
        expect(screen.getByText('Podcast')).toBeInTheDocument();
    });

    // Episodes are long and skipped around in, which is why podcasts keep the
    // skips that radio lost.
    it('skips back ten seconds and forward thirty', () => {
        const props = renderPodcast();

        fireEvent.click(screen.getByRole('button', { name: 'Back 10 seconds' }));
        fireEvent.click(screen.getByRole('button', { name: 'Forward 30 seconds' }));

        expect(props.onSkipBack).toHaveBeenCalledWith(10);
        expect(props.onSkipForward).toHaveBeenCalledWith(30);
    });

    it('skips by the steps this device saved, and follows a change at once', () => {
        localStorage.setItem(StorageKeys.deviceId, 'device');
        localStorage.setItem(StorageKeys.playbackPrefs('unknown', 'device'), JSON.stringify({ skipBackSeconds: 5, skipForwardSeconds: 15 }));
        const props = renderPodcast();

        fireEvent.click(screen.getByRole('button', { name: 'Back 5 seconds' }));
        fireEvent.click(screen.getByRole('button', { name: 'Forward 15 seconds' }));
        expect(props.onSkipBack).toHaveBeenCalledWith(5);
        expect(props.onSkipForward).toHaveBeenCalledWith(15);

        localStorage.setItem(StorageKeys.playbackPrefs('unknown', 'device'), JSON.stringify({ skipBackSeconds: 30, skipForwardSeconds: 30 }));
        act(() => announcePlaybackPrefsChanged());
        fireEvent.click(screen.getByRole('button', { name: 'Back 30 seconds' }));
        expect(props.onSkipBack).toHaveBeenLastCalledWith(30);
        expect(screen.getByRole('button', { name: 'Forward 30 seconds' })).toBeInTheDocument();
    });

    it('seeks from the position bar', () => {
        const props = renderPodcast();

        const bar = screen.getByRole('slider', { name: 'Playback position' });
        fireEvent.pointerDown(bar);
        fireEvent.change(bar, { target: { value: '900' } });
        expect(props.onSeek).not.toHaveBeenCalled();
        fireEvent.pointerUp(bar);

        expect(props.onSeek).toHaveBeenCalledTimes(1);
        expect(props.onSeek).toHaveBeenCalledWith(900);
    });

    it('shows the position and length', () => {
        renderPodcast();

        expect(screen.getByText('1:04')).toBeInTheDocument();
        expect(screen.getByText('31:02')).toBeInTheDocument();
    });

    it('shows hours for a long episode', () => {
        renderPodcast({ currentTime: 3900, duration: 7322 });

        expect(screen.getByText('1:05:00')).toBeInTheDocument();
        expect(screen.getByText('2:02:02')).toBeInTheDocument();
    });

    // Track navigation belongs to music; a podcast has no queue to step through.
    it('has no previous or next track', () => {
        renderPodcast();

        expect(screen.queryByRole('button', { name: /^Previous/ })).toBeNull();
        expect(screen.queryByRole('button', { name: /^Next/ })).toBeNull();
    });

    it('toggles play', () => {
        const props = renderPodcast();

        fireEvent.click(screen.getByRole('button', { name: 'Pause' }));

        expect(props.onTogglePlay).toHaveBeenCalledOnce();
    });

    it('has the shared volume control', () => {
        const props = renderPodcast();

        fireEvent.click(screen.getByRole('button', { name: 'Mute' }));

        expect(props.onVolumeChange).toHaveBeenCalledWith(0);
    });

    it('minimizes on Escape and focuses play on open', () => {
        const props = renderPodcast();

        expect(screen.getByRole('button', { name: 'Pause' })).toHaveFocus();
        fireEvent.keyDown(window, { key: 'Escape' });

        expect(props.onMinimize).toHaveBeenCalledOnce();
    });

    it('leaves Escape to a dialog open over the screen', () => {
        const props = renderPodcast();
        const modal = document.createElement('div');
        modal.setAttribute('aria-modal', 'true');
        modal.setAttribute('data-vora-over-player', '');
        document.body.appendChild(modal);

        fireEvent.keyDown(window, { key: 'Escape' });
        modal.remove();

        expect(props.onMinimize).not.toHaveBeenCalled();
    });

    it('closes the Audio panel on Escape or Close without minimizing, and gives focus back to the Audio pill', () => {
        const props = renderPodcast();
        const pill = screen.getByRole('button', { name: 'Audio' });

        fireEvent.click(pill);
        const panel = screen.getByRole('dialog', { name: 'Audio settings' });
        fireEvent.keyDown(within(panel).getByRole('button', { name: '15m, 15 minutes' }), { key: 'Escape' });
        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(props.onMinimize).not.toHaveBeenCalled();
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
        expect(props.onMinimize).not.toHaveBeenCalled();
    });

    it('stops and closes from the header', () => {
        const props = renderPodcast();

        fireEvent.click(screen.getByRole('button', { name: 'Stop and close player' }));

        expect(props.onClose).toHaveBeenCalledOnce();
    });

    it('falls back to the show name label when the episode has no subtitle', () => {
        renderPodcast({ episode: { ...episode, subtitle: undefined } });

        expect(screen.getAllByText('Podcast').length).toBeGreaterThan(0);
    });

    it('plays and pauses on Space, and seeks and changes the volume with Shift and the arrows', () => {
        const props = renderPodcast();

        fireEvent.keyDown(window, { key: ' ' });
        fireEvent.keyDown(window, { key: 'ArrowRight', shiftKey: true });
        fireEvent.keyDown(window, { key: 'ArrowDown', shiftKey: true });
        fireEvent.keyDown(window, { key: 'ArrowRight' });

        expect(props.onTogglePlay).toHaveBeenCalledTimes(1);
        expect(props.onSkipForward).toHaveBeenCalledTimes(1);
        expect(props.onSkipForward).toHaveBeenCalledWith(30);
        expect(props.onVolumeChange).toHaveBeenCalledWith(0.75);
    });

    it('opens an Audio panel with the sleep timer, lighting the last pick and offering End of current track as the other apps do', () => {
        const startSleepTimer = vi.fn();
        renderPodcast({}, { ...noSleepTimer, lastMinutes: 60, startSleepTimer });
        expect(screen.queryByRole('group', { name: 'Sleep timer' })).toBeNull();
        expect(screen.getByRole('button', { name: 'Audio' })).toHaveClass('vora-focus-fill');

        fireEvent.click(screen.getByRole('button', { name: 'Audio' }));
        const panel = document.getElementById('podcast-audio-settings');
        expect(panel).not.toBeNull();
        const picker = screen.getByRole('group', { name: 'Sleep timer' });
        const buttons = within(picker).getAllByRole('button');
        expect(buttons.map(visibleText)).toEqual(['5m', '15m', '30m', '45m', '60m', '90m', 'End of current track']);
        expect(buttons.filter(button => button.dataset.active === 'true').map(visibleText)).toEqual(['60m']);
        expect(within(picker).getByRole('button', { name: '60m, 60 minutes, last used' })).toHaveFocus();
        expect(within(picker).getByRole('button', { name: '60m, 60 minutes, last used' })).toBe(buttons.find(button => button.dataset.active === 'true'));

        fireEvent.click(within(picker).getByRole('button', { name: '15m, 15 minutes' }));
        fireEvent.click(within(picker).getByRole('button', { name: 'End of current track' }));
        expect(startSleepTimer.mock.calls).toEqual([[15], ['endOfTrack']]);
    });

    it('shows a running timer in the header and opens the Audio panel from it with focus on Cancel', () => {
        vi.useFakeTimers();
        try {
            const cancelSleepTimer = vi.fn();
            renderPodcast({}, { ...noSleepTimer, sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() + 90_000 }, cancelSleepTimer });

            const chip = screen.getByRole('button', { name: 'Sleep in 1:30' });
            act(() => { vi.advanceTimersByTime(1000); });
            expect(chip).toHaveTextContent('Sleep in 1:29');

            fireEvent.click(chip);
            const cancel = screen.getByRole('button', { name: 'Cancel the sleep timer' });
            expect(cancel).toHaveFocus();
            fireEvent.click(cancel);
            expect(cancelSleepTimer).toHaveBeenCalledTimes(1);
        } finally {
            vi.useRealTimers();
        }
    });

    it('reads End of track and After current track, the words the other apps use on a podcast too', () => {
        renderPodcast({}, { ...noSleepTimer, sleepTimer: { kind: 'endOfTrack' } });

        fireEvent.click(screen.getByRole('button', { name: 'Sleep timer End of track' }));
        expect(screen.getByText('After current track')).toBeInTheDocument();
        expect(screen.queryByText(/episode/)).toBeNull();
    });

    it('lets a D-pad reach the sleep timer chip and the Cancel button', () => {
        const place = (element: HTMLElement, left: number, top: number) => {
            vi.spyOn(element, 'getBoundingClientRect').mockReturnValue({ left, right: left + 60, top, bottom: top + 40, width: 60, height: 40, x: left, y: top, toJSON: () => ({}) } as DOMRect);
            Object.defineProperty(element, 'offsetWidth', { value: 60, configurable: true });
        };
        renderPodcast({}, { ...noSleepTimer, sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() + 30 * 60_000 } });
        const play = screen.getByRole('button', { name: 'Pause' });
        const chip = screen.getByRole('button', { name: /^Sleep in/ });
        place(chip, 400, 10);
        place(play, 400, 600);

        play.focus();
        fireEvent.keyDown(play, { key: 'ArrowUp' });
        expect(chip).toHaveFocus();

        fireEvent.click(screen.getByRole('button', { name: 'Audio' }));
        const audio = screen.getByRole('button', { name: 'Audio' });
        const cancel = screen.getByRole('button', { name: 'Cancel the sleep timer' });
        place(audio, 800, 600);
        place(cancel, 800, 400);
        audio.focus();
        fireEvent.keyDown(audio, { key: 'ArrowUp' });
        expect(cancel).toHaveFocus();
    });
});
