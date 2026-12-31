import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import ExpandableText from './ExpandableText';
import { stubTextHeights } from '../../../test/textHeights';

afterEach(() => {
    vi.restoreAllMocks();
    vi.unstubAllGlobals();
});

describe('ExpandableText', () => {
    it('offers no button when all of the text shows', () => {
        stubTextHeights({ full: 60, shown: 60 });
        render(<ExpandableText text="Short." lines={3} />);

        expect(screen.getByText('Short.')).toBeInTheDocument();
        expect(screen.queryByRole('button')).toBeNull();
    });

    it('opens and closes cut-off text with the mouse', async () => {
        stubTextHeights({ full: 200, shown: 60 });
        render(<ExpandableText text="Long." lines={3} />);
        const text = screen.getByText('Long.');
        expect(text.style.webkitLineClamp).toBe('3');

        const more = screen.getByRole('button', { name: 'Show more' });
        expect(more).toHaveAttribute('aria-expanded', 'false');
        expect(more).toHaveAttribute('aria-controls', text.id);
        await userEvent.click(more);

        expect(text.style.webkitLineClamp).toBe('');
        const less = screen.getByRole('button', { name: 'Show less' });
        expect(less).toHaveAttribute('aria-expanded', 'true');
        await userEvent.click(less);

        expect(text.style.webkitLineClamp).toBe('3');
        expect(screen.getByRole('button', { name: 'Show more' })).toBeInTheDocument();
    });

    it('opens from the keyboard and keeps focus on the button', async () => {
        stubTextHeights({ full: 200, shown: 60 });
        render(<ExpandableText text="Long." lines={3} />);

        await userEvent.tab();
        await userEvent.keyboard('{Enter}');

        expect(screen.getByRole('button', { name: 'Show less' })).toHaveFocus();
    });

    it('closes again when the text is another one', async () => {
        stubTextHeights({ full: 200, shown: 60 });
        const { rerender } = render(<ExpandableText text="First episode." lines={3} />);
        await userEvent.click(screen.getByRole('button', { name: 'Show more' }));

        rerender(<ExpandableText text="Second episode." lines={3} />);

        expect(screen.getByText('Second episode.').style.webkitLineClamp).toBe('3');
        expect(screen.getByRole('button', { name: 'Show more' })).toBeInTheDocument();
    });

    it('asks again when the text gets more or less room', () => {
        let resized: () => void = () => { };
        vi.stubGlobal('ResizeObserver', class {
            constructor(callback: () => void) { resized = callback; }
            observe() { }
            unobserve() { }
            disconnect() { }
        });
        const heights = stubTextHeights({ full: 60, shown: 60 });
        render(<ExpandableText text="A wide window fits it." lines={3} />);
        expect(screen.queryByRole('button')).toBeNull();

        heights.full = 200;
        act(() => resized());
        expect(screen.getByRole('button', { name: 'Show more' })).toBeInTheDocument();

        heights.full = 60;
        act(() => resized());
        expect(screen.queryByRole('button')).toBeNull();
    });

    it('holds the room for the lines and the button when asked to', () => {
        stubTextHeights({ full: 20, shown: 60 });
        render(<ExpandableText text="Short." lines={3} reserveSpace />);

        expect(screen.getByText('Short.').nextElementSibling).toHaveClass('min-h-8');
        expect(screen.queryByRole('button')).toBeNull();
    });
});
