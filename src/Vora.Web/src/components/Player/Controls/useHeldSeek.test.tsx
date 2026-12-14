import { describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { useHeldSeek } from './useHeldSeek';

function TimeshiftBar({ onSeek }: { onSeek: (seconds: number) => void }) {
    const { position, input } = useHeldSeek({ currentTime: 30, max: 100, onSeek });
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
