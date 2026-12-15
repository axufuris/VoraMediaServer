import { afterEach, describe, it, expect, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { useHeldSeek } from './useHeldSeek';

interface BarProps {
    onSeek: (seconds: number) => void;
    mediaKey?: string;
    currentTime?: number;
    arrowStepSeconds?: () => number;
}

function TimeshiftBar({ onSeek, mediaKey = 'channel-1', currentTime = 30, arrowStepSeconds }: BarProps) {
    const { position, input } = useHeldSeek({ mediaKey, currentTime, max: 100, onSeek, arrowStepSeconds });
    return (
        <>
            <input {...input} aria-label="Playback position" />
            <span data-testid="fill">{position}</span>
        </>
    );
}

describe('useHeldSeek without an arrow step of its own', () => {
    it('leaves the arrow keys to the player keys', () => {
        const onSeek = vi.fn();
        render(<TimeshiftBar onSeek={onSeek} />);
        const bar = screen.getByLabelText('Playback position');

        expect(fireEvent.keyDown(bar, { key: 'ArrowRight' })).toBe(true);
        fireEvent.keyUp(bar, { key: 'ArrowRight' });

        expect(onSeek).not.toHaveBeenCalled();
        expect(screen.getByTestId('fill')).toHaveTextContent('30');
    });

    it('shows the held place on the bar and seeks once when the pointer is let go', () => {
        const onSeek = vi.fn();
        render(<TimeshiftBar onSeek={onSeek} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.pointerDown(bar);
        fireEvent.change(bar, { target: { value: '12' } });
        fireEvent.change(bar, { target: { value: '18.5' } });
        expect(screen.getByTestId('fill')).toHaveTextContent('18.5');
        expect(onSeek).not.toHaveBeenCalled();

        fireEvent.pointerUp(bar);
        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(18.5);
        expect(screen.getByTestId('fill')).toHaveTextContent('30');
    });
});

describe('useHeldSeek when what is playing changes during a press', () => {
    afterEach(() => {
        vi.useRealTimers();
    });

    it('drops a drag that began on the previous track, and a new press seeks as usual', () => {
        const onSeek = vi.fn();
        const view = render(<TimeshiftBar onSeek={onSeek} mediaKey="track-1" currentTime={60} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.pointerDown(bar);
        fireEvent.change(bar, { target: { value: '95' } });
        expect(screen.getByTestId('fill')).toHaveTextContent('95');

        view.rerender(<TimeshiftBar onSeek={onSeek} mediaKey="track-2" currentTime={1} />);
        expect(screen.getByTestId('fill')).toHaveTextContent('1');
        fireEvent.change(bar, { target: { value: '90' } });
        expect(screen.getByTestId('fill')).toHaveTextContent('1');
        fireEvent.pointerUp(bar);
        fireEvent.input(bar, { target: { value: '90' } });
        fireEvent.change(bar, { target: { value: '90' } });
        expect(onSeek).not.toHaveBeenCalled();

        fireEvent.pointerDown(bar);
        fireEvent.change(bar, { target: { value: '40' } });
        fireEvent.pointerUp(bar);
        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(40);
    });

    it('still seeks for a screen reader once the dropped press has been let go', () => {
        vi.useFakeTimers();
        const onSeek = vi.fn();
        const view = render(<TimeshiftBar onSeek={onSeek} mediaKey="track-1" currentTime={60} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.pointerDown(bar);
        view.rerender(<TimeshiftBar onSeek={onSeek} mediaKey="track-2" currentTime={1} />);
        fireEvent.pointerUp(bar);
        act(() => { vi.runOnlyPendingTimers(); });

        fireEvent.input(bar, { target: { value: '70' } });
        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(70);
    });

    it('drops a held arrow key that began on the previous track', () => {
        const onSeek = vi.fn();
        const step = () => 10;
        const view = render(<TimeshiftBar onSeek={onSeek} mediaKey="track-1" currentTime={80} arrowStepSeconds={step} />);
        const bar = screen.getByLabelText('Playback position');

        fireEvent.keyDown(bar, { key: 'ArrowRight' });
        expect(screen.getByTestId('fill')).toHaveTextContent('90');

        view.rerender(<TimeshiftBar onSeek={onSeek} mediaKey="track-2" currentTime={2} arrowStepSeconds={step} />);
        expect(fireEvent.keyDown(bar, { key: 'ArrowRight', repeat: true })).toBe(false);
        expect(screen.getByTestId('fill')).toHaveTextContent('2');
        fireEvent.keyUp(bar, { key: 'ArrowRight' });
        expect(onSeek).not.toHaveBeenCalled();

        fireEvent.keyDown(bar, { key: 'ArrowRight' });
        fireEvent.keyUp(bar, { key: 'ArrowRight' });
        expect(onSeek).toHaveBeenCalledTimes(1);
        expect(onSeek).toHaveBeenCalledWith(12);
    });
});
