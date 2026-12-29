import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import SynthStyleMenu from './SynthStyleMenu';
import { NowPlayingShell } from './NowPlayingShell';

describe('SynthStyleMenu', () => {
    it('closes on Escape and claims the key, so the music screen stays full size', () => {
        const onClose = vi.fn();
        const onMinimize = vi.fn();
        render(
            <NowPlayingShell
                artworkKey="song"
                label="Now playing"
                onMinimize={onMinimize}
                onClose={() => { }}
                controls={<SynthStyleMenu id="synth-menu" style="bars" colors="theme" onStyle={vi.fn()} onColors={vi.fn()} onClose={onClose} />}
            >
                <div />
            </NowPlayingShell>
        );
        const current = screen.getByRole('button', { name: 'Bars' });
        expect(current).toHaveFocus();

        const notClaimed = fireEvent.keyDown(current, { key: 'Escape' });

        expect(notClaimed).toBe(false);
        expect(onClose).toHaveBeenCalledOnce();
        expect(onMinimize).not.toHaveBeenCalled();
    });

    it('claims a held Escape and closes nothing', () => {
        const onClose = vi.fn();
        const onMinimize = vi.fn();
        render(
            <NowPlayingShell
                artworkKey="song"
                label="Now playing"
                onMinimize={onMinimize}
                onClose={() => { }}
                controls={<SynthStyleMenu id="synth-menu" style="bars" colors="theme" onStyle={vi.fn()} onColors={vi.fn()} onClose={onClose} />}
            >
                <div />
            </NowPlayingShell>
        );

        const notClaimed = fireEvent.keyDown(screen.getByRole('button', { name: 'Bars' }), { key: 'Escape', repeat: true });

        expect(notClaimed).toBe(false);
        expect(onClose).not.toHaveBeenCalled();
        expect(onMinimize).not.toHaveBeenCalled();
    });
});
