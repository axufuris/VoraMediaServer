import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { declarationsOf, readTokensCss } from '../../../test/cssRules';
import { CloseButton, EpisodeNavButton, FullscreenButton, MaximizeButton, PlayPauseButton, SkipButton, SkipPromptButton, SubtitlesButton, VolumeControl } from './PlayerButtons';

const tokensCss = readTokensCss();

describe('SkipButton', () => {
    it.each(['sm', 'lg'] as const)('shows how far it skips at %s size and names it', size => {
        const onClick = vi.fn();
        render(<SkipButton seconds={15} direction="forward" size={size} onClick={onClick} />);

        const button = screen.getByRole('button', { name: 'Forward 15s' });
        expect(button).toHaveTextContent('15');
        fireEvent.click(button);
        expect(onClick).toHaveBeenCalledOnce();
    });
});

describe('player buttons on focus', () => {
    it('fill with the accent instead of a ring, with no inline colour in the way, in the mini bars, Live TV and the video player', () => {
        const none = () => { };
        render(
            <div data-vora-client="">
                <SkipButton seconds={10} direction="back" size="sm" onClick={none} />
                <SkipButton seconds={30} direction="forward" onClick={none} />
                <VolumeControl value={1} onChange={none} />
                <FullscreenButton onClick={none} />
                <SubtitlesButton onClick={none} isActive />
                <SubtitlesButton onClick={none} isActive={false} />
                <MaximizeButton onClick={none} />
                <EpisodeNavButton direction="previous" onClick={none} />
                <EpisodeNavButton direction="next" size="sm" onClick={none} />
                <CloseButton onClick={none} />
                <PlayPauseButton isPlaying onClick={none} size="sm" />
            </div>,
        );

        const pause = screen.getByRole('button', { name: 'Pause' });
        for (const button of screen.getAllByRole('button').filter(button => button !== pause)) {
            const name = button.getAttribute('aria-label');
            expect([name, button.classList.contains('vora-focus-fill'), button.style.color]).toEqual([name, true, '']);
        }
        expect(pause).toHaveClass('vora-play-button');
        expect([pause.style.background, pause.style.color]).toEqual(['', '']);
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-focus-fill.vora-focus-fill:not(:disabled):focus-visible')).toEqual(['outline: none', 'background: var(--vora-focus-fill, var(--vora-accent-500))', 'border-color: var(--vora-focus-fill, var(--vora-accent-500))', 'color: var(--vora-focus-text, var(--vora-accent-contrast))']);
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-play-button:not(:disabled):focus-visible')).toEqual(['outline: none', 'background: color-mix(in srgb, var(--vora-accent-500) 65%, var(--vora-text-primary))', 'scale: 1.1']);
    });

    it('marks subtitles on with a dot in the icon\'s colour as well as the colour, so the fill of focus leaves it showing', () => {
        render(
            <div>
                <SubtitlesButton onClick={() => { }} isActive />
                <SubtitlesButton onClick={() => { }} isActive={false} />
            </div>,
        );

        const [on, off] = screen.getAllByRole('button', { name: 'Subtitles' });
        expect(on).toHaveAttribute('aria-pressed', 'true');
        expect(on.querySelector('span.bg-current')).not.toBeNull();
        expect(off.querySelector('span.bg-current')).toBeNull();
    });

    it('fills a skip prompt on focus, the accent one with the deeper mix so its focus differs from its rest', () => {
        render(
            <div data-vora-client="">
                <SkipPromptButton label="Skip Intro" tone="accent" onClick={() => { }} />
                <SkipPromptButton label="Skip commercial" tone="neutral" onClick={() => { }} />
            </div>,
        );

        const accent = screen.getByRole('button', { name: 'Skip Intro' });
        const neutral = screen.getByRole('button', { name: 'Skip commercial' });
        expect([accent.classList.contains('vora-focus-fill'), accent.dataset.filled]).toEqual([true, 'true']);
        expect([neutral.classList.contains('vora-focus-fill'), neutral.dataset.filled]).toEqual([true, undefined]);
        for (const button of [accent, neutral]) expect([...button.classList].filter(name => name.startsWith('focus-visible:'))).toEqual([]);
        expect(declarationsOf(tokensCss, '[data-vora-client] .vora-focus-fill[data-filled="true"]:not(:disabled):focus-visible')).toEqual(['background: var(--vora-focus-fill, color-mix(in srgb, var(--vora-accent-500) 65%, var(--vora-text-primary)))', 'border-color: var(--vora-focus-fill, color-mix(in srgb, var(--vora-accent-500) 65%, var(--vora-text-primary)))']);
    });

    it('turns Close red on hover through a class, so focus can still fill it', () => {
        render(<CloseButton onClick={() => { }} />);
        expect(screen.getByRole('button', { name: 'Close player' })).toHaveClass('hover:text-[var(--vora-danger-text)]');
    });
});
