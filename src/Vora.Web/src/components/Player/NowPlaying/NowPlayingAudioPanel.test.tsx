import { afterEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen } from '@testing-library/react';
import { useState } from 'react';
import { NowPlayingAudioPanel, NowPlayingAudioPill } from './NowPlayingAudioPanel';

function Screen({ onMinimize, withModal = false }: { onMinimize: () => void; withModal?: boolean }) {
    const [open, setOpen] = useState(true);
    return (
        <div
            data-vora-client=""
            onKeyDown={e => { if (e.key === 'Escape') onMinimize(); }}
        >
            <NowPlayingAudioPill open={open} panelId="audio-panel" onClick={() => setOpen(v => !v)} />
            {open && (
                <NowPlayingAudioPanel id="audio-panel" onClose={() => setOpen(false)}>
                    <button type="button">5 minutes</button>
                    <input aria-label="Search" />
                </NowPlayingAudioPanel>
            )}
            {withModal && (
                <div role="dialog" aria-modal="true" aria-label="Save station">
                    <button type="button">Save</button>
                </div>
            )}
        </div>
    );
}

afterEach(() => cleanup());

describe('NowPlayingAudioPanel', () => {
    it('takes focus when it opens and closes on Escape wherever focus is, handing focus to its pill', () => {
        render(<Screen onMinimize={vi.fn()} />);
        expect(screen.getByRole('button', { name: '5 minutes' })).toHaveFocus();

        const pill = screen.getByRole('button', { name: 'Audio' });
        pill.focus();
        fireEvent.keyDown(pill, { key: 'Escape' });
        expect(screen.queryByRole('dialog', { name: 'Audio settings' })).toBeNull();
        expect(pill).toHaveFocus();
    });

    it('leaves Escape to a dialog opened over it', () => {
        const onMinimize = vi.fn();
        render(<Screen onMinimize={onMinimize} withModal />);
        const save = screen.getByRole('button', { name: 'Save' });
        save.focus();

        fireEvent.keyDown(save, { key: 'Escape' });

        expect(screen.getByRole('dialog', { name: 'Audio settings' })).toBeInTheDocument();
        expect(save).toHaveFocus();
        expect(onMinimize).toHaveBeenCalledTimes(1);
    });

    it('leaves Escape to a text field that has focus', () => {
        render(<Screen onMinimize={vi.fn()} />);
        const field = screen.getByRole('textbox', { name: 'Search' });
        field.focus();

        fireEvent.keyDown(field, { key: 'Escape' });

        expect(screen.getByRole('dialog', { name: 'Audio settings' })).toBeInTheDocument();
        expect(field).toHaveFocus();
    });
});
