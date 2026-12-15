import { beforeEach, describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { NowPlayingSeekBar } from './NowPlayingControls';
import { serverVault } from '../../../utils/serverVault';
import { StorageKeys } from '../../../utils/storageKeys';

describe('NowPlayingSeekBar', () => {
    it('spans the track length', () => {
        render(<NowPlayingSeekBar mediaKey="track-1" currentTime={110} duration={245} onSeek={() => { }} />);

        expect(screen.getByLabelText('Playback position')).toHaveAttribute('max', '245');
        expect(screen.getByText('4:05')).toBeInTheDocument();
    });

    it('does not fill up when the length is unknown', () => {
        render(<NowPlayingSeekBar mediaKey="track-1" currentTime={110} duration={Infinity} onSeek={() => { }} />);

        expect(screen.getByLabelText('Playback position')).toHaveAttribute('max', '0');
    });
});

describe('NowPlayingSeekBar seeking', () => {
    beforeEach(() => localStorage.clear());

    const renderBar = (currentTime = 10, serverId?: string) => {
        const onSeek = vi.fn();
        const view = render(<NowPlayingSeekBar mediaKey="track-1" currentTime={currentTime} duration={245} onSeek={onSeek} serverId={serverId} />);
        return { onSeek, bar: screen.getByLabelText('Playback position'), view };
    };

    it('seeks once, on release, to where the thumb was let go', () => {
        const { onSeek, bar } = renderBar();

        fireEvent.pointerDown(bar);
        fireEvent.change(bar, { target: { value: '60' } });
        fireEvent.change(bar, { target: { value: '90.5' } });
        expect(onSeek).not.toHaveBeenCalled();
        expect(screen.getByText('1:30')).toBeInTheDocument();

        fireEvent.pointerUp(bar);
        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(90.5);
    });

    it('keeps showing the held place while the player reports its own', () => {
        const { bar, view, onSeek } = renderBar();

        fireEvent.pointerDown(bar);
        fireEvent.change(bar, { target: { value: '90.5' } });
        view.rerender(<NowPlayingSeekBar mediaKey="track-1" currentTime={11.25} duration={245} onSeek={onSeek} />);

        expect(bar).toHaveValue('90.5');
        expect(screen.getByText('1:30')).toBeInTheDocument();
    });

    it('lets the browser keep the exact position, so a rounded value never fires a second seek', () => {
        const { bar } = renderBar(12.3456);

        expect(bar).toHaveAttribute('step', 'any');
        expect(bar).toHaveValue('12.3456');
    });

    it('seeks to the held place when the drag is cut short', () => {
        const cancelled = renderBar();
        fireEvent.pointerDown(cancelled.bar);
        fireEvent.change(cancelled.bar, { target: { value: '40' } });
        fireEvent.pointerCancel(cancelled.bar);
        expect(cancelled.onSeek).toHaveBeenCalledWith(40);
        cancelled.view.unmount();

        const blurred = renderBar();
        fireEvent.pointerDown(blurred.bar);
        fireEvent.change(blurred.bar, { target: { value: '50' } });
        fireEvent.blur(blurred.bar);
        expect(blurred.onSeek).toHaveBeenCalledWith(50);
    });

    it('seeks at once on a change with no pointer or key held, as a screen reader makes', () => {
        const { onSeek, bar } = renderBar();

        fireEvent.change(bar, { target: { value: '120' } });

        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(120);
    });

    it('moves forward 30 seconds on Right and back 10 on Left, and seeks once when the key is let go', () => {
        const { onSeek, bar } = renderBar(100);

        expect(fireEvent.keyDown(bar, { key: 'ArrowRight' })).toBe(false);
        fireEvent.keyDown(bar, { key: 'ArrowRight', repeat: true });
        fireEvent.keyDown(bar, { key: 'ArrowRight', repeat: true });
        fireEvent.keyDown(bar, { key: 'ArrowLeft', repeat: true });
        expect(onSeek).not.toHaveBeenCalled();
        expect(screen.getByText('3:00')).toBeInTheDocument();

        fireEvent.keyUp(bar, { key: 'ArrowLeft' });
        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(180);
    });

    it('stops at the start and at the end', () => {
        const start = renderBar(4);
        fireEvent.keyDown(start.bar, { key: 'ArrowLeft' });
        fireEvent.keyUp(start.bar, { key: 'ArrowLeft' });
        expect(start.onSeek).toHaveBeenCalledWith(0);
        start.view.unmount();

        const end = renderBar(240);
        fireEvent.keyDown(end.bar, { key: 'ArrowRight' });
        fireEvent.keyUp(end.bar, { key: 'ArrowRight' });
        expect(end.onSeek).toHaveBeenCalledWith(245);
    });

    it('does not move on the arrow keys while the length is unknown', () => {
        const onSeek = vi.fn();
        render(<NowPlayingSeekBar mediaKey="track-1" currentTime={42} duration={Infinity} onSeek={onSeek} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.keyDown(bar, { key: 'ArrowRight' });
        fireEvent.keyUp(bar, { key: 'ArrowRight' });

        expect(onSeek).not.toHaveBeenCalled();
    });

    it('reads the position out as a time, not as the seconds the bar holds', () => {
        const { bar } = renderBar(79.5401785714286);
        expect(bar).toHaveAttribute('aria-valuetext', '1:19');

        fireEvent.pointerDown(bar);
        fireEvent.change(bar, { target: { value: '125.5' } });
        expect(bar).toHaveAttribute('aria-valuetext', '2:05');
    });

    it('leaves Shift and the other modifiers with the arrows to the player keys', () => {
        const { onSeek, bar } = renderBar(100);

        expect(fireEvent.keyDown(bar, { key: 'ArrowRight', shiftKey: true })).toBe(true);
        fireEvent.keyUp(bar, { key: 'ArrowRight', shiftKey: true });

        expect(onSeek).not.toHaveBeenCalled();
        expect(screen.getByText('1:40')).toBeInTheDocument();
    });

    it('holds a key the browser moves the bar for, such as Home, until it is let go', () => {
        const { onSeek, bar } = renderBar(100);

        fireEvent.keyDown(bar, { key: 'Home' });
        fireEvent.change(bar, { target: { value: '0' } });
        expect(onSeek).not.toHaveBeenCalled();

        fireEvent.keyUp(bar, { key: 'Home' });
        expect(onSeek).toHaveBeenCalledWith(0);
    });

    it('steps by the skips saved for the profile of the server the media plays from', () => {
        const tokenFor = (profileId: string) => `header.${btoa(JSON.stringify({ sub: profileId }))}.signature`;
        localStorage.setItem(StorageKeys.deviceId, 'device-1');
        localStorage.setItem(StorageKeys.profileToken, tokenFor('profile-1'));
        serverVault.addOrUpdateServer({ id: 'second', name: 'Second', url: 'http://second', token: tokenFor('profile-2'), profileId: 'profile-2', isAdmin: false });
        localStorage.setItem(StorageKeys.playbackPrefs('profile-1', 'device-1'), JSON.stringify({ skipBackSeconds: 15, skipForwardSeconds: 15 }));
        localStorage.setItem(StorageKeys.playbackPrefs('profile-2', 'device-1'), JSON.stringify({ skipBackSeconds: 30, skipForwardSeconds: 5 }));

        const { onSeek, bar } = renderBar(100, 'second');
        fireEvent.keyDown(bar, { key: 'ArrowRight' });
        fireEvent.keyUp(bar, { key: 'ArrowRight' });
        expect(onSeek).toHaveBeenLastCalledWith(105);

        fireEvent.keyDown(bar, { key: 'ArrowLeft' });
        fireEvent.keyUp(bar, { key: 'ArrowLeft' });
        expect(onSeek).toHaveBeenLastCalledWith(70);
    });
});
