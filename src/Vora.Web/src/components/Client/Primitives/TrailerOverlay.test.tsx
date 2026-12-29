import { describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import TrailerOverlay, { type TrailerSource } from './TrailerOverlay';

function TrailerPage() {
    const [playing, setPlaying] = useState<TrailerSource | null>(null);
    return (
        <>
            <button type="button">Before</button>
            <button type="button" onClick={() => setPlaying({ name: 'Trailer', videoKey: 'abc', site: 'YouTube' })}>Play trailer</button>
            <TrailerOverlay trailer={playing} onClose={() => setPlaying(null)} />
        </>
    );
}

describe('TrailerOverlay', () => {
    it('focuses its Close button as a fill inside its own portal scope, outside the client wrapper', () => {
        const onClose = vi.fn();
        render(
            <div data-vora-client="">
                <TrailerOverlay trailer={{ name: 'Trailer', videoKey: 'abc', site: 'YouTube' }} onClose={onClose} />
            </div>
        );

        const close = screen.getByTitle('Close video');
        expect(close).toHaveClass('vora-focus-fill');
        expect(close).not.toHaveAttribute('style');
        expect(close.closest('[data-vora-portal]')).not.toBeNull();
        expect(close.closest('[data-vora-client]')).toBeNull();

        fireEvent.click(close);
        expect(onClose).toHaveBeenCalledTimes(1);
    });

    it('opens on Close, closes on Escape and gives focus back to the button that opened it', async () => {
        render(<TrailerPage />);
        const opener = screen.getByRole('button', { name: 'Play trailer' });

        await userEvent.click(opener);
        expect(screen.getByRole('dialog', { name: 'Trailer' })).toBeInTheDocument();
        expect(screen.getByTitle('Close video')).toHaveFocus();

        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        expect(screen.queryByRole('dialog')).toBeNull();
        expect(opener).toHaveFocus();
    });

    it('gives focus back to its opener when Close is clicked', async () => {
        render(<TrailerPage />);
        const opener = screen.getByRole('button', { name: 'Play trailer' });

        await userEvent.click(opener);
        await userEvent.click(screen.getByTitle('Close video'));

        expect(screen.queryByRole('dialog')).toBeNull();
        expect(opener).toHaveFocus();
    });

    it('keeps Tab between Close and the video, and brings focus back from the page behind', async () => {
        render(<TrailerPage />);

        await userEvent.click(screen.getByRole('button', { name: 'Play trailer' }));
        const close = screen.getByTitle('Close video');
        const video = screen.getByTitle('Trailer');

        await userEvent.tab();
        expect(video).toHaveFocus();
        await userEvent.tab();
        expect(close).toHaveFocus();
        await userEvent.tab({ shift: true });
        expect(video).toHaveFocus();

        screen.getByRole('button', { name: 'Before' }).focus();
        await userEvent.tab();
        expect(close).toHaveFocus();
    });
});
