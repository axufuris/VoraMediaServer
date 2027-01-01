export const MARK_COLORS = ['Yellow', 'Green', 'Blue', 'Pink', 'Purple'] as const;
export type MarkColor = (typeof MARK_COLORS)[number];

const ON_LIGHT: Record<MarkColor, string> = { Yellow: '#ffd966', Green: '#a8dba0', Blue: '#a3cdf5', Pink: '#f7b3cc', Purple: '#d0bcf2' };
const ON_DARK: Record<MarkColor, string> = { Yellow: '#5c4a00', Green: '#1f4d24', Blue: '#163f66', Pink: '#662040', Purple: '#43306e' };
const ON_UNDERLINE: Record<MarkColor, string> = { Yellow: '#d9a400', Green: '#4f9d45', Blue: '#3f8fd6', Pink: '#d9608c', Purple: '#8f6ad0' };

export const selectionOn = (background: string): { background: string; text: string } =>
    (isDark(background) ? { background: '#2f5d92', text: '#ffffff' } : { background: '#b4d8fe', text: '#1f1f1f' });

function isDark(background: string): boolean {
    const parts = background.startsWith('#')
        ? (background.slice(1).match(background.length === 4 ? /./g : /../g) ?? []).map(part => parseInt(part.length === 1 ? part + part : part, 16))
        : (background.match(/[\d.]+/g) ?? []).map(Number);
    const [red = 255, green = 255, blue = 255] = parts;
    return red * 0.299 + green * 0.587 + blue * 0.114 < 128;
}

export const underlineColorOn = (color: MarkColor, background: string): string => (isDark(background) ? ON_LIGHT : ON_UNDERLINE)[color];
export const tickColorOn = (background: string): string => (isDark(background) ? '#ffffff' : '#1f1f1f');
export const markColorOn = (color: MarkColor, background: string): string => (isDark(background) ? ON_DARK : ON_LIGHT)[color];
