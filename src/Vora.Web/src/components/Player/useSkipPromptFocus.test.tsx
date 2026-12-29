import { describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import { useRef } from 'react';
import { useSkipPromptFocus } from './useSkipPromptFocus';
import { usePlayerKeyboard } from './Controls/usePlayerKeyboard';
import { SkipPromptButton } from './Controls/PlayerButtons';

interface HarnessProps {
    shownKey: string | null;
    held?: boolean;
    onSkip?: () => void;
    onPlayPause?: () => void;
    onSkipForward?: (seconds: number) => void;
    fullPlayer?: boolean;
}

function Harness({ shownKey, held = false, onSkip = vi.fn(), onPlayPause = vi.fn(), onSkipForward = vi.fn(), fullPlayer = false }: HarnessProps) {
    const home = useRef<HTMLDivElement>(null);
    const button = useRef<HTMLButtonElement>(null);
    useSkipPromptFocus({ shownKey, held, button, home });
    usePlayerKeyboard({
        enabled: true,
        canSeek: true,
        volume: 0.5,
        isPlaying: true,
        onPlayPause,
        onSkipForward,
        onSkipBackward: vi.fn(),
        onVolume: vi.fn(),
    });
    return (
        <>
            <button type="button">Behind the player</button>
            <div ref={home} tabIndex={-1} data-testid="player" data-vora-full-player={fullPlayer ? '' : undefined}>
                <button type="button">Subtitles</button>
                {shownKey && <SkipPromptButton ref={button} label={shownKey.startsWith('commercial') ? 'Skip commercial' : 'Skip Intro'} tone="accent" onClick={onSkip} />}
            </div>
        </>
    );
}

const skipButton = () => screen.getByRole('button', { name: /^Skip/ });

describe('useSkipPromptFocus', () => {
    it('takes focus when a skip prompt appears, so Enter or OK presses it', () => {
        const onSkip = vi.fn();
        const { rerender } = render(<Harness shownKey={null} onSkip={onSkip} />);

        rerender(<Harness shownKey="intro:90.00" onSkip={onSkip} />);

        expect(skipButton()).toHaveFocus();
        fireEvent.click(document.activeElement as HTMLElement);
        expect(onSkip).toHaveBeenCalledTimes(1);
    });

    it('puts focus back on the control that had it when the prompt leaves', () => {
        const { rerender } = render(<Harness shownKey={null} />);
        screen.getByRole('button', { name: 'Subtitles' }).focus();

        rerender(<Harness shownKey="intro:90.00" />);
        expect(skipButton()).toHaveFocus();

        rerender(<Harness shownKey={null} />);
        expect(screen.getByRole('button', { name: 'Subtitles' })).toHaveFocus();
    });

    it('hands focus to the player, never the page, when nothing in the player had it', () => {
        const { rerender } = render(<Harness shownKey={null} />);
        screen.getByRole('button', { name: 'Behind the player' }).focus();

        rerender(<Harness shownKey="intro:90.00" />);
        rerender(<Harness shownKey={null} />);

        expect(screen.getByTestId('player')).toHaveFocus();
        expect(document.activeElement).not.toBe(document.body);
    });

    it('leaves focus alone while a panel or a dialog is open', () => {
        const { rerender } = render(<Harness shownKey={null} />);
        const subtitles = screen.getByRole('button', { name: 'Subtitles' });
        subtitles.focus();

        rerender(<Harness shownKey="intro:90.00" held />);
        expect(subtitles).toHaveFocus();

        const dialog = document.createElement('div');
        dialog.setAttribute('aria-modal', 'true');
        document.body.appendChild(dialog);
        rerender(<Harness shownKey="credits-to-end" />);
        expect(subtitles).toHaveFocus();
        dialog.remove();
    });

    it('takes focus over a page dialog left under the full-size player, but not past one of its own or one over it', () => {
        const pageModal = document.createElement('div');
        pageModal.setAttribute('aria-modal', 'true');
        document.body.appendChild(pageModal);
        const { rerender } = render(<Harness shownKey={null} fullPlayer />);
        const subtitles = screen.getByRole('button', { name: 'Subtitles' });
        subtitles.focus();

        rerender(<Harness shownKey="intro:90.00" fullPlayer />);
        expect(skipButton()).toHaveFocus();

        subtitles.focus();
        const ownModal = document.createElement('div');
        ownModal.setAttribute('aria-modal', 'true');
        screen.getByTestId('player').appendChild(ownModal);
        rerender(<Harness shownKey="credits-to-end" fullPlayer />);
        expect(subtitles).toHaveFocus();
        ownModal.remove();

        const overModal = document.createElement('div');
        overModal.setAttribute('aria-modal', 'true');
        overModal.setAttribute('data-vora-over-player', '');
        document.body.appendChild(overModal);
        rerender(<Harness shownKey="commercial:600-720" fullPlayer />);
        expect(subtitles).toHaveFocus();
        overModal.remove();
        pageModal.remove();
    });

    it('does not take focus back once the viewer moved off it, until the next prompt', () => {
        const { rerender } = render(<Harness shownKey="intro:90.00" />);
        expect(skipButton()).toHaveFocus();

        const subtitles = screen.getByRole('button', { name: 'Subtitles' });
        subtitles.focus();
        rerender(<Harness shownKey="intro:90.00" held />);
        rerender(<Harness shownKey="intro:90.00" />);
        expect(subtitles).toHaveFocus();

        rerender(<Harness shownKey={null} />);
        expect(subtitles).toHaveFocus();

        rerender(<Harness shownKey="intro:90.00" />);
        expect(subtitles).toHaveFocus();

        rerender(<Harness shownKey="commercial:600-720" />);
        expect(skipButton()).toHaveFocus();
    });

    it('keeps Space as play and pause and the arrows as seek on a focused prompt, without pressing it', () => {
        const onSkip = vi.fn();
        const onPlayPause = vi.fn();
        const onSkipForward = vi.fn();
        render(<Harness shownKey="intro:90.00" onSkip={onSkip} onPlayPause={onPlayPause} onSkipForward={onSkipForward} />);
        const skip = skipButton();
        expect(skip).toHaveFocus();

        let spaceDown = true;
        let spaceUp = true;
        act(() => {
            spaceDown = fireEvent.keyDown(skip, { key: ' ' });
            spaceUp = fireEvent.keyUp(skip, { key: ' ' });
        });
        fireEvent.keyDown(skip, { key: 'ArrowRight' });

        expect(onPlayPause).toHaveBeenCalledTimes(1);
        expect(spaceDown).toBe(false);
        expect(spaceUp).toBe(false);
        expect(onSkipForward).toHaveBeenCalledWith(30);
        expect(onSkip).not.toHaveBeenCalled();
        expect(fireEvent.keyDown(skip, { key: 'Enter' })).toBe(true);
    });
});
