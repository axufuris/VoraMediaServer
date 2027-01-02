import { act, fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { TabStrip } from './Tabs';

const TABS = ['Books', 'Series', 'Authors'].map(label => ({ key: label, label }));

/** jsdom lays nothing out, so the row gets its widths from here. */
function widths(row: HTMLElement, { client, content }: { client: number; content: number }) {
    Object.defineProperty(row, 'clientWidth', { configurable: true, value: client });
    Object.defineProperty(row, 'scrollWidth', { configurable: true, value: content });
}

function scrollTo(row: HTMLElement, left: number) {
    row.scrollLeft = left;
    fireEvent.scroll(row);
}

const arrow = (end: 'before' | 'after') => document.querySelector<HTMLElement>(`[data-more="${end}"]`);

describe('ScrollStrip', () => {
    beforeEach(() => { Element.prototype.scrollBy = vi.fn(); });
    afterEach(() => vi.restoreAllMocks());

    it('has an arrow only at an end with more tabs past it', () => {
        render(<TabStrip tabs={TABS} active="Books" onChange={() => undefined} />);
        const row = screen.getByRole('tablist');
        expect(arrow('before')).toBeNull();
        expect(arrow('after')).toBeNull();

        widths(row, { client: 200, content: 500 });
        scrollTo(row, 0);
        expect(arrow('before')).toBeNull();
        expect(arrow('after')).not.toBeNull();

        scrollTo(row, 100);
        expect(arrow('before')).not.toBeNull();
        expect(arrow('after')).not.toBeNull();

        scrollTo(row, 300);
        expect(arrow('before')).not.toBeNull();
        expect(arrow('after')).toBeNull();
    });

    it('notices a tab that arrives later', async () => {
        const { rerender } = render(<TabStrip tabs={TABS.slice(0, 1)} active="Books" onChange={() => undefined} />);
        widths(screen.getByRole('tablist'), { client: 200, content: 500 });
        await act(async () => rerender(<TabStrip tabs={TABS} active="Books" onChange={() => undefined} />));
        expect(arrow('after')).not.toBeNull();
    });

    it('scrolls with its arrow, and keeps it out of the way of the keys and a screen reader', () => {
        const onChange = vi.fn();
        render(<TabStrip tabs={TABS} active="Books" onChange={onChange} />);
        const row = screen.getByRole('tablist');
        widths(row, { client: 200, content: 500 });
        scrollTo(row, 0);

        fireEvent.click(arrow('after')!);
        expect(row.scrollBy).toHaveBeenCalledWith(expect.objectContaining({ left: expect.any(Number) }));
        expect(onChange).not.toHaveBeenCalled();
        expect(arrow('after')).toHaveAttribute('tabindex', '-1');
        expect(screen.queryAllByRole('button')).toHaveLength(0);
        expect(screen.getAllByRole('tab')).toHaveLength(3);
    });

    it('lets a finger that starts on the arrow drag the row, without also paging it', () => {
        render(<TabStrip tabs={TABS} active="Books" onChange={() => undefined} />);
        const row = screen.getByRole('tablist');
        widths(row, { client: 200, content: 500 });
        scrollTo(row, 0);

        const after = arrow('after')!;
        const finger = { pointerId: 1, pointerType: 'touch' };
        fireEvent.pointerDown(after, { ...finger, clientX: 190 });
        fireEvent.pointerMove(window, { ...finger, clientX: 186 });
        expect(row.scrollLeft).toBe(0);
        fireEvent.pointerMove(window, { ...finger, clientX: 110 });
        expect(row.scrollLeft).toBe(80);
        fireEvent.pointerMove(window, { ...finger, pointerId: 2, clientX: 10 });
        expect(row.scrollLeft).toBe(80);
        fireEvent.pointerUp(window, { ...finger, clientX: 110 });
        fireEvent.click(after);
        expect(row.scrollBy).not.toHaveBeenCalled();
        fireEvent.pointerMove(window, { ...finger, clientX: 20 });
        expect(row.scrollLeft).toBe(80);

        fireEvent.pointerDown(after, { ...finger, clientX: 190 });
        fireEvent.pointerUp(window, { ...finger, clientX: 190 });
        fireEvent.click(after);
        expect(row.scrollBy).toHaveBeenCalledTimes(1);
    });
});
