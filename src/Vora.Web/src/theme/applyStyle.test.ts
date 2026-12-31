import { beforeEach, describe, expect, it } from 'vitest';
import { applyStyle } from './applyStyle';

const root = document.documentElement;
const read = (name: string) => root.style.getPropertyValue(`--vora-${name}`);

describe('applyStyle', () => {
    beforeEach(() => applyStyle(root, undefined));

    it('writes the shapes a template asks for', () => {
        applyStyle(root, { buttons: { shape: 'pill', radius: 6 }, tabs: { style: 'underline' }, cards: { radius: 0 } });

        expect(read('shape-button')).toBe('var(--vora-radius-pill)');
        expect(read('shape-tab')).toBe('0px');
        expect(read('shape-card')).toBe('0px');
        expect(root.getAttribute('data-vora-tabs')).toBe('underline');
    });

    it('lets one device have its own poster size', () => {
        applyStyle(root, {
            rows: { posterSize: 'large', devices: { phone: { posterSize: 'small' } } },
            grids: { devices: { web: { columns: 6 } } },
        });

        expect(read('row-scale-wide')).toBe('1.25');
        expect(read('row-scale-phone')).toBe('0.8');
        expect(read('grid-columns-wide')).toBe('repeat(6, minmax(0, 1fr))');
        expect(read('grid-columns-phone')).toBe('');
    });

    it('sizes cast and Extras pictures apart from the posters', () => {
        applyStyle(root, {
            rows: { posterSize: 'large' },
            cast: { pictureSize: 'small', devices: { phone: { pictureSize: 'large' } } },
        });

        expect([read('cast-scale-wide'), read('cast-scale-phone'), read('extras-scale-wide')]).toEqual(['0.8', '1.25', '']);
    });

    it('marks a glass template and leaves a solid one alone', () => {
        applyStyle(root, { surfaces: { look: 'tinted' } });
        expect(root.getAttribute('data-vora-look')).toBe('tinted');

        applyStyle(root, { surfaces: { look: 'solid' } });
        expect(root.hasAttribute('data-vora-look')).toBe(false);
    });

    it('writes what an admin theme gives its menu, top bar, fields and size', () => {
        applyStyle(root, {
            fields: { radius: 3, fill: '#101010' }, sidebar: { fill: '#202020', openText: '#ffffff' }, topBar: { text: '#eeeeee' }, page: { size: 'compact' },
        });

        expect([read('shape-field'), read('field-fill'), read('sidebar-fill'), read('sidebar-open-text')]).toEqual(['3px', '#101010', '#202020', '#ffffff']);
        expect(root.getAttribute('data-vora-size')).toBe('compact');
        expect(root.hasAttribute('data-vora-sidebar-text')).toBe(false);
        expect(root.hasAttribute('data-vora-top-bar-text')).toBe(true);
    });

    it('goes back to the normal look when the next template has no style', () => {
        applyStyle(root, { buttons: { shape: 'square', fill: '#112233' }, cards: { showTitles: false }, navigation: { placement: 'floating', radius: 20 } });
        applyStyle(root, undefined);

        for (const name of ['shape-button', 'button-fill', 'nav-radius']) expect(read(name)).toBe('');
        expect(root.hasAttribute('data-vora-nav')).toBe(false);
        expect(root.hasAttribute('data-vora-poster-titles')).toBe(false);
    });
});
