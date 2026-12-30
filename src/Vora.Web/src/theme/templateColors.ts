import type { TokenColors, TokenMisc } from './types';

export interface Rgba { r: number; g: number; b: number; a: number }

export function parseColor(value: string | undefined): Rgba | null {
    const text = value?.trim() ?? '';
    const hex = /^#([0-9a-f]{3,4}|[0-9a-f]{6}|[0-9a-f]{8})$/i.exec(text)?.[1];
    if (hex) {
        const full = hex.length <= 4 ? [...hex].map(c => c + c).join('') : hex;
        const channel = (index: number) => parseInt(full.slice(index * 2, index * 2 + 2), 16);
        return { r: channel(0), g: channel(1), b: channel(2), a: full.length === 8 ? channel(3) / 255 : 1 };
    }
    const parts = /^rgba?\(\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*(?:,\s*((?:\d*\.)?\d+)\s*)?\)$/i.exec(text);
    if (!parts) return null;
    const channel = (part: string) => Math.min(255, Number(part));
    return { r: channel(parts[1]), g: channel(parts[2]), b: channel(parts[3]), a: parts[4] === undefined ? 1 : Math.min(1, Number(parts[4])) };
}

export function toHex({ r, g, b }: Rgba): string {
    return '#' + [r, g, b].map(channel => Math.round(channel).toString(16).padStart(2, '0')).join('');
}

/** `#hex` when solid and `rgba()` when not: the forms every client can read. */
export function formatColor(color: Rgba): string {
    if (color.a >= 1) return toHex(color);
    return `rgba(${Math.round(color.r)}, ${Math.round(color.g)}, ${Math.round(color.b)}, ${Math.round(color.a * 100) / 100})`;
}

const WHITE: Rgba = { r: 255, g: 255, b: 255, a: 1 };
const BLACK: Rgba = { r: 0, g: 0, b: 0, a: 1 };

function mix(color: Rgba, other: Rgba, amount: number): string {
    const channel = (key: 'r' | 'g' | 'b') => color[key] + (other[key] - color[key]) * amount;
    return toHex({ r: channel('r'), g: channel('g'), b: channel('b'), a: 1 });
}

function brightness({ r, g, b }: Rgba): number {
    const linear = (channel: number) => {
        const c = channel / 255;
        return c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
    };
    return 0.2126 * linear(r) + 0.7152 * linear(g) + 0.0722 * linear(b);
}

// Where black and white text read equally well.
const isLight = (color: Rgba) => brightness(color) > 0.179;

export type MainColor = 'bgCanvas' | 'bgSurface' | 'textPrimary' | 'accent500';

/** The colors that belong with a main one, so picking four colors gives a whole palette. */
export function colorFamily(main: MainColor, value: string, current: TokenColors): { colors: Partial<TokenColors>; misc?: Partial<TokenMisc> } {
    const color = parseColor(value);
    if (!color) return { colors: { [main]: value } };
    const canvas = parseColor(main === 'bgCanvas' ? value : current.bgCanvas) ?? BLACK;
    const fade = (alpha: number) => formatColor({ ...color, a: alpha });

    switch (main) {
        case 'bgCanvas':
            return { colors: { bgCanvas: value, bgSunken: mix(color, BLACK, isLight(color) ? 0.05 : 0.3), bgOverlay: fade(0.85), textInverse: toHex(color) } };
        case 'bgSurface': {
            const raised = mix(color, isLight(color) ? BLACK : WHITE, 0.05);
            return { colors: { bgSurface: value, bgRaised: raised }, misc: { skeletonShimmer: raised } };
        }
        case 'textPrimary':
            return {
                colors: {
                    textPrimary: value,
                    textSecondary: mix(color, canvas, 0.2),
                    textMuted: mix(color, canvas, 0.42),
                    textDisabled: mix(color, canvas, 0.68),
                    borderSubtle: fade(0.08),
                    borderStrong: fade(0.16),
                },
            };
        case 'accent500':
            return {
                colors: {
                    accent500: value,
                    accentHover: mix(color, WHITE, 0.18),
                    accentActive: mix(color, BLACK, 0.18),
                    accentSoft: fade(0.16),
                    accentSoftHover: fade(0.24),
                    accentText: isLight(canvas) ? mix(color, BLACK, 0.3) : mix(color, WHITE, 0.35),
                    accentContrast: isLight(color) ? '#111111' : '#ffffff',
                    borderFocus: value,
                },
                misc: { accentFocusRing: fade(0.28) },
            };
    }
}
