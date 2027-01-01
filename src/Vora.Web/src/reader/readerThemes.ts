import type { ReaderColors } from './readingTypes';

export type ReaderThemeId = 'light' | 'sepia' | 'dark' | 'black' | 'contrast';

export const READER_THEMES: Record<ReaderThemeId, ReaderColors> = {
    light: { background: '#ffffff', text: '#1f1f1f', link: '#0b5cad', highlight: '#ffd966' },
    sepia: { background: '#f5ecd9', text: '#3d2f1f', link: '#8a4b08', highlight: '#f2c260' },
    dark: { background: '#1c1c1e', text: '#d6d6d6', link: '#8ab4f8', highlight: '#4d3f00' },
    black: { background: '#000000', text: '#c4c4c4', link: '#8ab4f8', highlight: '#4a3b00' },
    contrast: { background: '#000000', text: '#ffffff', link: '#ffff00', highlight: '#0000c8' },
};

export const DEFAULT_THEME: ReaderThemeId = 'sepia';
