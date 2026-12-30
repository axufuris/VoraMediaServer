import { describe, expect, it } from 'vitest';
import { colorFamily, formatColor, parseColor } from './templateColors';
import { voraCinema } from './clientTemplates/voraCinema';

const colors = voraCinema.tokens.colors;

describe('templateColors', () => {
    it('reads and writes the forms every client can read', () => {
        expect(formatColor(parseColor('#0af')!)).toBe('#00aaff');
        expect(formatColor(parseColor('#00aaff80')!)).toBe('rgba(0, 170, 255, 0.5)');
        expect(formatColor(parseColor('rgba(1, 2, 3, .25)')!)).toBe('rgba(1, 2, 3, 0.25)');
        expect(parseColor('tomato')).toBeNull();
    });

    it('puts dark text on a light accent and light text on a dark one', () => {
        expect(colorFamily('accent500', '#ffe08a', colors).colors.accentContrast).toBe('#111111');
        expect(colorFamily('accent500', '#5b21b6', colors).colors.accentContrast).toBe('#ffffff');
    });

    it('mixes quiet text from the text color toward the background', () => {
        const { textPrimary, textMuted, borderSubtle } = colorFamily('textPrimary', '#ffffff', { ...colors, bgCanvas: '#000000' }).colors;
        expect(textPrimary).toBe('#ffffff');
        expect(textMuted).toBe('#949494');
        expect(borderSubtle).toBe('rgba(255, 255, 255, 0.08)');
    });
});
