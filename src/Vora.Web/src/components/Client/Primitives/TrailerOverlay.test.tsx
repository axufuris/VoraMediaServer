import { describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import TrailerOverlay, { type TrailerSource } from './TrailerOverlay';
import { PlayerCoversPageContext } from '../../../contexts/playerCover';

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

    it('sends focus that leaves the video either way back to Close, so Tab out of the player never reaches the browser or the page', async () => {
        render(<TrailerPage />);

        await userEvent.click(screen.getByRole('button', { name: 'Play trailer' }));
        const close = screen.getByTitle('Close video');
        const video = screen.getByTitle('Trailer');
        const [before, after] = Array.from(document.querySelectorAll<HTMLElement>('[data-focus-sentinel]'));
        expect(before.compareDocumentPosition(video) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
        expect(after.compareDocumentPosition(video) & Node.DOCUMENT_POSITION_PRECEDING).toBeTruthy();
        expect(after.nextElementSibling).toBeNull();

        act(() => { after.focus(); });
        expect(close).toHaveFocus();
        act(() => { before.focus(); });
        expect(close).toHaveFocus();
    });

    it('is inert and not modal under a full-size player, and leaves Escape to the player', () => {
        const onClose = vi.fn();
        render(
            <PlayerCoversPageContext.Provider value>
                <div data-vora-full-player="" />
                <TrailerOverlay trailer={{ name: 'Trailer', videoKey: 'abc', site: 'YouTube' }} onClose={onClose} />
            </PlayerCoversPageContext.Provider>
        );

        const overlay = screen.getByRole('dialog', { hidden: true });
        expect(overlay).toHaveAttribute('inert');
        expect(overlay).not.toHaveAttribute('aria-modal');
        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onClose).not.toHaveBeenCalled();
    });
});
