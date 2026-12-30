import { describe, expect, it } from 'vitest';
import { readSetting, withSetting } from './templateDraft';

describe('templateDraft', () => {
    it('changes one setting and leaves the original alone', () => {
        const draft = { name: 'Beach', tokens: { colors: {} } };
        const changed = withSetting(draft, 'style.grids.devices.tv.columns', 6);
        expect(readSetting(changed, 'style.grids.devices.tv.columns')).toBe(6);
        expect(draft).toEqual({ name: 'Beach', tokens: { colors: {} } });
    });

    it('takes out a setting with the blocks it leaves empty, but never the colors block', () => {
        const draft = { tokens: { colors: { accent500: '#fff' } }, style: { tabs: { style: 'filled' }, buttons: { shape: 'pill' } } };
        const one = withSetting(draft, 'style.tabs.style', undefined);
        expect(one.style).toEqual({ buttons: { shape: 'pill' } });
        expect(withSetting(one, 'style.buttons.shape', undefined)).toEqual({ tokens: { colors: { accent500: '#fff' } } });
        expect(withSetting(draft, 'tokens.colors.accent500', undefined).tokens).toEqual({ colors: {} });
    });

    it('keeps false as a choice of its own', () => {
        expect(readSetting(withSetting({}, 'style.cards.showTitles', false), 'style.cards.showTitles')).toBe(false);
    });
});
