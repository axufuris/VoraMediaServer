import { vi } from 'vitest';

// jsdom lays nothing out, so every element is 0 high. This gives them the
// height of the whole text and of the part that shows.
export function stubTextHeights(heights: { full: number; shown: number }) {
    vi.spyOn(Element.prototype, 'scrollHeight', 'get').mockImplementation(() => heights.full);
    vi.spyOn(Element.prototype, 'clientHeight', 'get').mockImplementation(() => heights.shown);
    return heights;
}
