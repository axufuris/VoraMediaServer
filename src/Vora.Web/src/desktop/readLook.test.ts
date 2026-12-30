import { afterEach, describe, expect, it, vi } from 'vitest';
import { readDesktopLook } from './readLook';

const TOKENS: Record<string, string> = {
    '--vora-button-fill': 'rgba(255, 255, 255, 0.1)',
    '--vora-shape-button': '1e10px',
    '--vora-radius-lg': '14px',
};

function fakeStyles() {
    vi.spyOn(window, 'getComputedStyle').mockImplementation(element => {
        const { style } = element as HTMLElement;
        const token = (value: string) => value.match(/var\((.+)\)/)?.[1] ?? '';
        return {
            color: TOKENS[token(style.color)] ?? `rgb(1, 2, 3)`,
            borderTopLeftRadius: TOKENS[token(style.borderRadius)] ?? '10px',
            getPropertyValue: (name: string) => TOKENS[name] ?? '',
        } as CSSStyleDeclaration;
    });
}

describe('the look sent to the desktop app', () => {
    afterEach(() => vi.restoreAllMocks());

    it('has every color, only the button colors the template sets, and corners in pixels', () => {
        fakeStyles();
        const look = readDesktopLook(document.body);

        expect(Object.values(look.colors).every(color => color === 'rgb(1, 2, 3)')).toBe(true);
        expect(look.button).toEqual({ fill: 'rgba(255, 255, 255, 0.1)', text: undefined, border: undefined });
        expect(look.radii).toEqual({ button: 9999, field: 10, callout: 10, panel: 14 });
    });

    it('leaves nothing behind in the page', () => {
        fakeStyles();
        const before = document.body.childElementCount;
        readDesktopLook(document.body);
        expect(document.body.childElementCount).toBe(before);
    });
});
