import { describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import TrailerOverlay, { type TrailerSource } from './TrailerOverlay';
import { PlayerCoversPageContext } from '../../../contexts/playerCover';
import { appRoot } from '../../../test/appRoot';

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

    it('leaves Tab from Close into the video to the browser, wraps Tab from the video to Close, and brings focus back from the page behind', async () => {
        render(<TrailerPage />, { container: appRoot() });

        await userEvent.click(screen.getByRole('button', { name: 'Play trailer' }));
        const close = screen.getByTitle('Close video');
        const video = screen.getByTitle('Trailer');

        expect(close).toHaveFocus();
        expect(fireEvent.keyDown(close, { key: 'Tab' })).toBe(true);

        act(() => { video.focus(); });
        expect(fireEvent.keyDown(video, { key: 'Tab' })).toBe(false);
        expect(close).toHaveFocus();

        act(() => { screen.getByRole('button', { name: 'Before' }).focus(); });
        expect(close).toHaveFocus();
    });

    it('sends focus that leaves the video either way back to Close, so Tab out of the player never reaches the browser or the page', async () => {
        render(<TrailerPage />);

        await userEvent.click(screen.getByRole('button', { name: 'Play trailer' }));
        const close = screen.getByTitle('Close video');
        const video = screen.getByTitle('Trailer');
        const sentinels = Array.from(document.querySelectorAll<HTMLElement>('[data-focus-sentinel]'));
        expect(sentinels).toHaveLength(1);
        const [after] = sentinels;
        expect(close.nextElementSibling).toBe(video);
        expect(video.nextElementSibling).toBe(after);
        expect(after.nextElementSibling).toBeNull();

        act(() => { after.focus(); });
        expect(close).toHaveFocus();
    });

    it('answers Shift+Tab on Close by putting focus after the video and leaving the key to the browser, which steps into the video from its end', async () => {
        render(<TrailerPage />);

        await userEvent.click(screen.getByRole('button', { name: 'Play trailer' }));
        const close = screen.getByTitle('Close video');
        const after = document.querySelector<HTMLElement>('[data-focus-sentinel]');
        expect(close).toHaveFocus();

        expect(fireEvent.keyDown(close, { key: 'Tab', shiftKey: true })).toBe(true);
        expect(after).toHaveFocus();
    });

    it('closes when a player comes up over the page, which takes the video out and stops the trailer', async () => {
        function CoveredPage() {
            const [covered, setCovered] = useState(false);
            return (
                <PlayerCoversPageContext.Provider value={covered}>
                    <button type="button" onClick={() => setCovered(true)}>Play episode</button>
                    <TrailerPage />
                </PlayerCoversPageContext.Provider>
            );
        }
        render(<CoveredPage />);

        await userEvent.click(screen.getByRole('button', { name: 'Play trailer' }));
        expect(screen.getByTitle('Trailer')).toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: 'Play episode' }));
        await act(async () => { });

        expect(screen.queryByRole('dialog', { hidden: true })).toBeNull();
        expect(screen.queryByTitle('Trailer')).toBeNull();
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
