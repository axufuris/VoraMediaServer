import { afterEach, describe, expect, it, vi } from 'vitest';
import { prefersReducedMotion } from './reducedMotion';

describe('prefersReducedMotion', () => {
    const original = window.matchMedia;

    afterEach(() => {
        window.matchMedia = original;
    });

    const answering = (matches: boolean) => vi.fn((query: string): MediaQueryList => ({
        matches,
        media: query,
        onchange: null,
        addListener: vi.fn(),
        removeListener: vi.fn(),
        addEventListener: vi.fn(),
        removeEventListener: vi.fn(),
        dispatchEvent: vi.fn(),
    }));

    it('follows the reduced motion setting', () => {
        window.matchMedia = answering(true);
        expect(prefersReducedMotion()).toBe(true);
        expect(window.matchMedia).toHaveBeenCalledWith('(prefers-reduced-motion: reduce)');

        window.matchMedia = answering(false);
        expect(prefersReducedMotion()).toBe(false);
    });

    it('allows motion where the browser cannot tell', () => {
        Object.defineProperty(window, 'matchMedia', { configurable: true, writable: true, value: undefined });
        expect(prefersReducedMotion()).toBe(false);
    });
});
