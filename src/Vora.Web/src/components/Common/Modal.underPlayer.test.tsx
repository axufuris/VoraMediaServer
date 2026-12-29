import { describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { useCallback, useState, type ReactNode } from 'react';
import { flushSync } from 'react-dom';
import { Modal } from './Modal';
import MediaInfoDialog from '../Media/MediaInfoDialog';
import { NowPlayingShell } from '../Player/NowPlaying/NowPlayingShell';
import { PlayerCoversPageContext } from '../../contexts/playerCover';
import { SleepTimerContext, type SleepTimerContextType } from '../../contexts/useSleepTimer';
import { modalAbovePlayer } from '../../utils/playerLayer';

const noSleepTimer: SleepTimerContextType = { sleepTimer: null, lastMinutes: 30, startSleepTimer: vi.fn(), cancelSleepTimer: vi.fn() };

interface PageProps {
    pageDialog: 'modal' | 'info';
    openedOverPlayer: boolean;
    onPageDialogClose: () => void;
}

function PlayerHost({ startsFull, children }: { startsFull: boolean; children: ReactNode }) {
    const [playerFull, setPlayerFull] = useState(startsFull);
    const minimize = useCallback(() => flushSync(() => setPlayerFull(false)), []);

    return (
        <SleepTimerContext.Provider value={noSleepTimer}>
            <PlayerCoversPageContext.Provider value={playerFull}>
                <span data-testid="expand-player" onClick={() => setPlayerFull(true)} />
                {children}
                {playerFull && (
                    <NowPlayingShell artworkKey="song" label="Now playing" onMinimize={minimize} onClose={() => { }} controls={<button type="button">Play</button>}>
                        <p>Song</p>
                    </NowPlayingShell>
                )}
            </PlayerCoversPageContext.Provider>
        </SleepTimerContext.Provider>
    );
}

function Page({ pageDialog, openedOverPlayer, onPageDialogClose }: PageProps) {
    const [dialogOpen, setDialogOpen] = useState(!openedOverPlayer);
    const [renders, setRenders] = useState(0);
    const close = () => onPageDialogClose();

    return (
        <div data-renders={renders}>
            <span data-testid="open-page-dialog" onClick={() => setDialogOpen(true)} />
            <span data-testid="render-page-again" onClick={() => setRenders(count => count + 1)} />
            {pageDialog === 'modal' && (
                <Modal isOpen={dialogOpen} onClose={close}>
                    <p>Edit metadata</p>
                </Modal>
            )}
            {pageDialog === 'info' && dialogOpen && <MediaInfoDialog parts={[]} placement="fixed" onClose={close} />}
        </div>
    );
}

const renderPage = (props: PageProps) => render(
    <PlayerHost startsFull={props.openedOverPlayer}>
        <Page {...props} />
    </PlayerHost>
);

const pressEscape = () => {
    const event = new KeyboardEvent('keydown', { key: 'Escape', bubbles: true, cancelable: true });
    act(() => { window.dispatchEvent(event); });
    return event;
};

const fullPlayer = () => document.querySelector('[data-vora-full-player]');

describe('a page dialog left under a full-size player', () => {
    it.each(['modal', 'info'] as const)('stays open when the %s listens after the player and the minimize commits between the two listeners', pageDialog => {
        const onClose = vi.fn();
        renderPage({ pageDialog, openedOverPlayer: true, onPageDialogClose: onClose });
        fireEvent.click(screen.getByTestId('open-page-dialog'));
        expect(fullPlayer()).not.toBeNull();

        const event = pressEscape();

        expect(fullPlayer()).toBeNull();
        expect(event.defaultPrevented).toBe(true);
        expect(onClose).not.toHaveBeenCalled();
        expect(screen.getByRole('dialog')).toBeInTheDocument();
    });

    it.each(['modal', 'info'] as const)('keeps its listener ahead of the player while the page renders it again, so the %s is left alone and closes on the next Escape', pageDialog => {
        const onClose = vi.fn();
        renderPage({ pageDialog, openedOverPlayer: false, onPageDialogClose: onClose });
        fireEvent.click(screen.getByTestId('expand-player'));
        fireEvent.click(screen.getByTestId('render-page-again'));
        fireEvent.click(screen.getByTestId('render-page-again'));

        pressEscape();
        expect(fullPlayer()).toBeNull();
        expect(onClose).not.toHaveBeenCalled();

        pressEscape();
        expect(onClose).toHaveBeenCalledOnce();
    });

    it.each(['modal', 'info'] as const)('is inert and not modal while the player covers it, and modal again once the player minimizes (%s)', pageDialog => {
        renderPage({ pageDialog, openedOverPlayer: false, onPageDialogClose: vi.fn() });
        const dialog = screen.getByRole('dialog');
        const layer = dialog.parentElement as HTMLElement;
        expect(dialog).toHaveAttribute('aria-modal', 'true');
        expect(layer).not.toHaveAttribute('inert');

        fireEvent.click(screen.getByTestId('expand-player'));
        expect(dialog).not.toHaveAttribute('aria-modal');
        expect(layer).toHaveAttribute('inert');
        expect(modalAbovePlayer()).toBe(false);

        fireEvent.click(screen.getByTestId('render-page-again'));
        expect(dialog).not.toHaveAttribute('aria-modal');

        pressEscape();
        expect(dialog).toHaveAttribute('aria-modal', 'true');
        expect(layer).not.toHaveAttribute('inert');
    });

    it('keeps a modal inside the player modal while the player covers the page', () => {
        render(
            <PlayerCoversPageContext.Provider value>
                <div data-vora-full-player="">
                    <Modal isOpen onClose={vi.fn()}>
                        <p>Save station</p>
                    </Modal>
                </div>
            </PlayerCoversPageContext.Provider>
        );
        const dialog = screen.getByRole('dialog');
        expect(dialog).toHaveAttribute('aria-modal', 'true');
        expect(dialog.parentElement).not.toHaveAttribute('inert');
        expect(modalAbovePlayer()).toBe(true);
    });
});
