import { describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import RadioNowPlaying from './RadioNowPlaying';
import type { IptvChannelVM } from '../../api/Iptv/iptvAdminService';
import type { PlayableMedia } from '../../contexts/usePlayer';
import { SleepTimerContext, type SleepTimerContextType } from '../../contexts/useSleepTimer';
import { declarationsOf, readTokensCss, ruleComesAfter } from '../../test/cssRules';

const visibleText = (element: HTMLElement) => Array.from(element.childNodes)
    .filter(node => !(node instanceof HTMLElement && node.classList.contains('sr-only')))
    .map(node => node.textContent)
    .join('');

const noSleepTimer: SleepTimerContextType = { sleepTimer: null, lastMinutes: 30, startSleepTimer: vi.fn(), cancelSleepTimer: vi.fn() };

const channel = (id: string, name: string): IptvChannelVM => ({
    id,
    playlistId: 'p1',
    externalChannelId: id,
    name,
    groupTitle: '1930',
    streamUrl: `https://example.test/${id}`,
    isHiddenByAdmin: false,
    kind: 'Radio',
});

const stations = [channel('walm', 'Classic Vinyl HD'), channel('kexp', 'KEXP'), channel('wfmu', 'WFMU')];

const station: PlayableMedia = {
    id: 'walm',
    title: 'Classic Vinyl HD',
    subtitle: '1930',
    streamUrl: 'https://example.test/walm',
    playbackContextType: 'LiveRadio',
};

const renderRadio = (overrides: Partial<Parameters<typeof RadioNowPlaying>[0]> = {}, sleep: SleepTimerContextType = noSleepTimer) => {
    const props = {
        station,
        stations,
        isPlaying: true,
        isLoading: false,
        streamError: null,
        volume: 0.8,
        onVolumeChange: vi.fn(),
        onTogglePlay: vi.fn(),
        onPreviousStation: vi.fn(),
        onNextStation: vi.fn(),
        onSelectStation: vi.fn(),
        onMinimize: vi.fn(),
        onClose: vi.fn(),
        ...overrides,
    };
    render(<SleepTimerContext.Provider value={sleep}><div data-vora-client=""><RadioNowPlaying {...props} /></div></SleepTimerContext.Provider>);
    return props;
};

describe('radio now playing', () => {
    // A live stream has no position to move within.
    it('fills every control on focus instead of a ring, with no inline colour in the way', () => {
        renderRadio();
        for (const name of ['Minimize', 'Stop and close player', 'Previous station', 'Next station', 'Mute', 'Stations', 'Audio']) {
            const button = screen.getByRole('button', { name });
            expect([name, button.classList.contains('vora-focus-fill')]).toEqual([name, true]);
            expect([name, button.style.color]).toEqual([name, '']);
        }
        const play = screen.getByRole('button', { name: 'Pause' });
        expect(play).toHaveClass('vora-play-button');
        expect(play.style.background).toBe('');
    });

    it('has no skip back or skip forward', () => {
        renderRadio();

        expect(screen.queryByRole('button', { name: /10/ })).toBeNull();
        expect(screen.queryByRole('button', { name: /30/ })).toBeNull();
        expect(screen.queryByRole('slider', { name: 'Playback position' })).toBeNull();
    });

    it('changes station with previous and next', () => {
        const props = renderRadio();

        fireEvent.click(screen.getByRole('button', { name: 'Next station' }));
        fireEvent.click(screen.getByRole('button', { name: 'Previous station' }));

        expect(props.onNextStation).toHaveBeenCalledOnce();
        expect(props.onPreviousStation).toHaveBeenCalledOnce();
    });

    it('cannot change station when there is only one', () => {
        renderRadio({ stations: [stations[0]] });

        expect(screen.getByRole('button', { name: 'Next station' })).toBeDisabled();
        expect(screen.getByRole('button', { name: 'Previous station' })).toBeDisabled();
    });

    it('shows the station and that it is live', () => {
        renderRadio();

        expect(screen.getByRole('heading', { name: 'Classic Vinyl HD' })).toBeInTheDocument();
        expect(screen.getByText('On air')).toBeInTheDocument();
        expect(screen.getByText('Live Radio')).toBeInTheDocument();
    });

    it('says it is tuning in while the stream loads', () => {
        renderRadio({ isLoading: true });

        expect(screen.getByText('Tuning in…')).toBeInTheDocument();
        expect(screen.queryByText('On air')).toBeNull();
    });

    it('shows a stream error instead of claiming to be on air', () => {
        renderRadio({ streamError: 'This station could not be played.' });

        expect(screen.getByRole('alert')).toHaveTextContent('This station could not be played.');
        expect(screen.queryByText('On air')).toBeNull();
    });

    it('opens the station list and plays the one picked', () => {
        const props = renderRadio();

        const toggle = screen.getByRole('button', { name: 'Stations' });
        expect([toggle.getAttribute('aria-expanded'), toggle.hasAttribute('aria-pressed'), toggle.hasAttribute('aria-haspopup')]).toEqual(['false', false, false]);
        fireEvent.click(toggle);
        expect(toggle).toHaveAttribute('aria-expanded', 'true');
        expect(toggle).toHaveAttribute('aria-controls', screen.getByRole('complementary', { name: 'Stations' }).id);
        expect(toggle.getAttribute('aria-controls')).not.toBe('');

        fireEvent.click(screen.getByRole('button', { name: /KEXP/ }));

        expect(props.onSelectStation).toHaveBeenCalledWith(stations[1]);
    });

    it('marks the current station in the list', () => {
        renderRadio();
        fireEvent.click(screen.getByRole('button', { name: 'Stations' }));

        expect(screen.getByRole('button', { name: /Classic Vinyl HD/ })).toHaveAttribute('aria-current', 'true');
        expect(screen.getByRole('button', { name: /WFMU/ })).toHaveAttribute('aria-current', 'false');
    });

    it('fills a focused station row with the accent and never rings it, the current one included', () => {
        renderRadio();
        fireEvent.click(screen.getByRole('button', { name: 'Stations' }));
        const tokensCss = readTokensCss();

        for (const name of [/Classic Vinyl HD/, /WFMU/]) {
            const row = screen.getByRole('button', { name });
            expect(row).toHaveClass('vora-queue-row');
            expect(row).not.toHaveClass('vora-row-interactive');
            expect(row.style.background).toBe('');
            expect(row.style.borderColor).toBe('');
            for (const text of Array.from(row.querySelectorAll<HTMLElement>('div.truncate'))) expect(text.style.color).toBe('');
        }
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-queue-row:focus-visible')).toEqual(['outline: none', 'background: var(--vora-accent-500)', 'border-color: var(--vora-accent-500)', 'color: var(--vora-accent-contrast)']);
        expect(ruleComesAfter(tokensCss, '[data-vora-client] .vora-queue-row:focus-visible', '[data-vora-client] .vora-queue-row[aria-current="true"]')).toBe(true);
    });

    it('hides the station list toggle when there are no stations to list', () => {
        renderRadio({ stations: [] });

        expect(screen.queryByRole('button', { name: 'Stations' })).toBeNull();
    });

    it('minimizes on Escape', () => {
        const props = renderRadio();

        fireEvent.keyDown(window, { key: 'Escape' });

        expect(props.onMinimize).toHaveBeenCalledOnce();
    });

    it('leaves Escape to a dialog open over the screen', () => {
        const props = renderRadio();
        const modal = document.createElement('div');
        modal.setAttribute('aria-modal', 'true');
        modal.setAttribute('data-vora-over-player', '');
        document.body.appendChild(modal);

        fireEvent.keyDown(window, { key: 'Escape' });
        modal.remove();

        expect(props.onMinimize).not.toHaveBeenCalled();
    });

    it('closes the Audio panel on Escape or Close without minimizing, and gives focus back to the Audio pill', () => {
        const props = renderRadio();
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

    it('focuses play on open so a remote has somewhere to start', () => {
        renderRadio();

        expect(screen.getByRole('button', { name: 'Pause' })).toHaveFocus();
    });

    it('stops and closes from the header', () => {
        const props = renderRadio();

        fireEvent.click(screen.getByRole('button', { name: 'Stop and close player' }));

        expect(props.onClose).toHaveBeenCalledOnce();
    });

    it('plays and pauses on Space and changes the volume with Shift and Up or Down', () => {
        const props = renderRadio();

        const shiftRight = new KeyboardEvent('keydown', { key: 'ArrowRight', shiftKey: true, bubbles: true, cancelable: true });
        fireEvent.keyDown(window, { key: ' ' });
        fireEvent.keyDown(window, { key: 'ArrowUp', shiftKey: true });
        window.dispatchEvent(shiftRight);

        expect(props.onTogglePlay).toHaveBeenCalledTimes(1);
        expect(props.onVolumeChange).toHaveBeenCalledWith(0.85);
        expect(shiftRight.defaultPrevented).toBe(false);
    });

    it('opens an Audio panel with the sleep timer, without an end of track a live station never reaches', () => {
        const startSleepTimer = vi.fn();
        renderRadio({}, { ...noSleepTimer, startSleepTimer });

        for (const name of ['Stations', 'Audio']) {
            expect(screen.getByRole('button', { name })).toHaveClass('vora-focus-fill');
        }
        fireEvent.click(screen.getByRole('button', { name: 'Audio' }));
        expect(document.getElementById('radio-audio-settings')).not.toBeNull();
        const picker = screen.getByRole('group', { name: 'Sleep timer' });
        const buttons = within(picker).getAllByRole('button');
        expect(buttons.map(visibleText)).toEqual(['5m', '15m', '30m', '45m', '60m', '90m']);
        expect(buttons.filter(button => button.dataset.active === 'true').map(visibleText)).toEqual(['30m']);
        expect(within(picker).getByRole('button', { name: '30m, 30 minutes, last used' })).toBe(buttons.find(button => button.dataset.active === 'true'));
        expect(within(picker).getByRole('button', { name: '30m, 30 minutes, last used' })).toHaveFocus();

        fireEvent.click(within(picker).getByRole('button', { name: '90m, 90 minutes' }));
        expect(startSleepTimer).toHaveBeenCalledWith(90);
    });

    it('shows a running timer in the header', () => {
        renderRadio({}, { ...noSleepTimer, sleepTimer: { kind: 'duration', minutes: 5, endsAt: Date.now() + 5 * 60_000 + 500 } });

        fireEvent.click(screen.getByRole('button', { name: 'Sleep in 5:00' }));
        expect(screen.getByRole('button', { name: 'Cancel the sleep timer' })).toHaveFocus();
    });
});
