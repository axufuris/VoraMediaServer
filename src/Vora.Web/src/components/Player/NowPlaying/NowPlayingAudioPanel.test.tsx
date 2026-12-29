import { afterEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { NowPlayingAudioPanel, NowPlayingAudioPill } from './NowPlayingAudioPanel';
import { NowPlayingShell } from './NowPlayingShell';

function Screen({ onMinimize, withModal = false }: { onMinimize: () => void; withModal?: boolean }) {
    const [open, setOpen] = useState(true);
    return (
        <div data-vora-client="">
            <NowPlayingShell
                artworkKey="carousel"
                label="Now playing"
                onMinimize={onMinimize}
                onClose={() => { }}
                controls={
                    <>
                        <NowPlayingAudioPill open={open} panelId="audio-panel" onClick={() => setOpen(v => !v)} />
                        {open && (
                            <NowPlayingAudioPanel id="audio-panel" onClose={() => setOpen(false)}>
                                <button type="button">5 minutes</button>
                                <select aria-label="EQ preset"><option>Off</option><option>Vocal</option></select>
                                <input aria-label="Search" />
                            </NowPlayingAudioPanel>
                        )}
                    </>
                }
                overlays={withModal && (
                    <div role="dialog" aria-modal="true" aria-label="Save station">
                        <button type="button">Save</button>
                    </div>
                )}
            >
                <div />
            </NowPlayingShell>
        </div>
    );
}

afterEach(() => cleanup());

describe('NowPlayingAudioPill', () => {
    it('says it opens the Audio settings dialog it points at, as the sleep timer chip does', () => {
        render(<NowPlayingAudioPill open={false} panelId="audio-panel" onClick={() => { }} />);
        const pill = screen.getByRole('button', { name: 'Audio' });
        expect([pill.getAttribute('aria-haspopup'), pill.getAttribute('aria-expanded'), pill.getAttribute('aria-controls'), pill.hasAttribute('aria-pressed')]).toEqual(['dialog', 'false', 'audio-panel', false]);
    });
});

describe('NowPlayingAudioPanel', () => {
    it('closes on one Escape and leaves the held repeats to no one, so the screen stays full size', () => {
        const onMinimize = vi.fn();
        render(<Screen onMinimize={onMinimize} />);

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(fireEvent.keyDown(window, { key: 'Escape', repeat: true })).toBe(false);
        expect(onMinimize).not.toHaveBeenCalled();

        fireEvent.keyDown(window, { key: 'Escape' });
        expect(onMinimize).toHaveBeenCalledOnce();
    });

    it('stays open on a held Escape that began before it took the key', () => {
        render(<Screen onMinimize={vi.fn()} />);
        expect(fireEvent.keyDown(window, { key: 'Escape', repeat: true })).toBe(false);
        expect(screen.getByRole('dialog', { name: 'Audio settings' })).toBeInTheDocument();
    });

    it('takes focus when it opens and closes on Escape wherever focus is, handing focus to its pill', () => {
        const onMinimize = vi.fn();
        render(<Screen onMinimize={onMinimize} />);
        expect(screen.getByRole('button', { name: '5 minutes' })).toHaveFocus();

        const pill = screen.getByRole('button', { name: 'Audio' });
        pill.focus();
        fireEvent.keyDown(pill, { key: 'Escape' });
        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(pill).toHaveFocus();
        expect(onMinimize).not.toHaveBeenCalled();
    });

    it('closes on Escape from a select, which is not text entry', () => {
        const onMinimize = vi.fn();
        render(<Screen onMinimize={onMinimize} />);
        const select = screen.getByRole('combobox', { name: 'EQ preset' });
        select.focus();

        fireEvent.keyDown(select, { key: 'Escape' });

        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(screen.getByRole('button', { name: 'Audio' })).toHaveFocus();
        expect(onMinimize).not.toHaveBeenCalled();
    });

    it('leaves Escape to a dialog opened over it, and the screen stays', () => {
        const onMinimize = vi.fn();
        render(<Screen onMinimize={onMinimize} withModal />);
        const save = screen.getByRole('button', { name: 'Save' });
        save.focus();

        fireEvent.keyDown(save, { key: 'Escape' });

        expect(screen.getByRole('dialog', { name: 'Audio settings' })).toBeInTheDocument();
        expect(save).toHaveFocus();
        expect(onMinimize).not.toHaveBeenCalled();
    });

    it('closes on Escape over a page dialog left under the screen', () => {
        const onMinimize = vi.fn();
        const pageModal = document.createElement('div');
        pageModal.setAttribute('aria-modal', 'true');
        document.body.appendChild(pageModal);
        render(<Screen onMinimize={onMinimize} />);

        fireEvent.keyDown(window, { key: 'Escape' });
        pageModal.remove();

        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(onMinimize).not.toHaveBeenCalled();
    });

    it('leaves Escape to a text field that has focus', () => {
        render(<Screen onMinimize={vi.fn()} />);
        const field = screen.getByRole('textbox', { name: 'Search' });
        field.focus();

        fireEvent.keyDown(field, { key: 'Escape' });

        expect(screen.getByRole('dialog', { name: 'Audio settings' })).toBeInTheDocument();
        expect(field).toHaveFocus();
    });

    it('leaves an Escape something earlier in the capture phase already claimed', () => {
        const claim = (e: KeyboardEvent) => { if (e.key === 'Escape') e.preventDefault(); };
        window.addEventListener('keydown', claim, true);
        const onMinimize = vi.fn();
        render(<Screen onMinimize={onMinimize} />);

        fireEvent.keyDown(screen.getByRole('button', { name: '5 minutes' }), { key: 'Escape' });
        window.removeEventListener('keydown', claim, true);

        expect(screen.getByRole('dialog', { name: 'Audio settings' })).toBeInTheDocument();
        expect(onMinimize).not.toHaveBeenCalled();
    });
});
