import { useCallback, useState } from 'react';
import { DEFAULT_THEME, READER_THEMES, type ReaderThemeId } from '../../../reader/readerThemes';
import type { ReaderColors, ReaderFont, ReaderLook } from '../../../reader/readingTypes';

export type ReaderThemeChoice = ReaderThemeId | 'app';

export interface ReaderPreferences extends Omit<ReaderLook, 'colors'> {
    theme: ReaderThemeChoice;
}

const LOOK_KEY = 'reader_look';
const TIPS_KEY = 'reader_tips_seen';

export const TEXT_SCALES = [0.8, 0.9, 1, 1.15, 1.3, 1.5, 1.75, 2, 2.5];
export const DEFAULT_PREFERENCES: ReaderPreferences = {
    theme: DEFAULT_THEME, font: 'literata', textScale: 1, bold: false, lineHeight: null, wordSpacing: null,
    margins: 'normal', justify: null, hyphens: null, layout: 'pages', spreads: true,
};

const FONTS: ReaderFont[] = ['literata', 'publisher', 'sans', 'opendyslexic'];

function readPreferences(): ReaderPreferences {
    try {
        const saved = JSON.parse(localStorage.getItem(LOOK_KEY) ?? '{}') as Partial<ReaderPreferences>;
        const merged = { ...DEFAULT_PREFERENCES, ...saved };
        if (merged.theme !== 'app' && !(merged.theme in READER_THEMES)) merged.theme = DEFAULT_THEME;
        if (!FONTS.includes(merged.font)) merged.font = DEFAULT_PREFERENCES.font;
        if (!TEXT_SCALES.includes(merged.textScale)) merged.textScale = 1;
        return merged;
    } catch {
        return DEFAULT_PREFERENCES;
    }
}

export function useReaderPreferences(): [ReaderPreferences, (change: Partial<ReaderPreferences>) => void] {
    const [preferences, setPreferences] = useState(readPreferences);
    const change = useCallback((next: Partial<ReaderPreferences>) => setPreferences(before => {
        const merged = { ...before, ...next };
        localStorage.setItem(LOOK_KEY, JSON.stringify(merged));
        return merged;
    }), []);
    return [preferences, change];
}

export const tipsSeen = (): boolean => localStorage.getItem(TIPS_KEY) === 'true';
export const rememberTipsSeen = (): void => localStorage.setItem(TIPS_KEY, 'true');

function brightness(color: string): number {
    const [red = 0, green = 0, blue = 0] = (color.match(/[\d.]+/g) ?? []).map(Number);
    return (red * 299 + green * 587 + blue * 114) / 1000;
}

function templateColors(within: HTMLElement): ReaderColors {
    const probe = document.createElement('span');
    within.appendChild(probe);
    const resolve = (token: string): string => {
        probe.style.color = `var(${token})`;
        return getComputedStyle(probe).color;
    };
    const background = resolve('--vora-bg-canvas');
    const colors = {
        background,
        text: resolve('--vora-text-primary'),
        link: resolve('--vora-accent-text'),
        highlight: READER_THEMES[brightness(background) < 128 ? 'dark' : 'light'].highlight,
    };
    probe.remove();
    return colors;
}

export function colorsFor(theme: ReaderThemeChoice, within: HTMLElement): ReaderColors {
    return theme === 'app' ? templateColors(within) : READER_THEMES[theme];
}
