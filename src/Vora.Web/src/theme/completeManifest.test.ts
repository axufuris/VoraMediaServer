import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { applyTheme } from './applyTheme';
import { completeManifest } from './completeManifest';
import { voraAurora } from './clientTemplates/voraAurora';
import { voraCinema } from './clientTemplates/voraCinema';
import type { PartialThemeManifest } from './types';

const assets = 'https://vora.example/api/templates/snow/assets/';
const snow: PartialThemeManifest = {
    id: 'snow',
    name: 'Snow',
    version: '1.0.0',
    tokens: { colors: { accent500: '#ff0000' }, radii: { md: '20px' } },
    backgrounds: { canvas: { image: 'snow.jpg' } },
};

describe('completeManifest', () => {
    it('keeps what the template sets and takes the rest from its parent', () => {
        const manifest = completeManifest(snow, voraCinema, assets);

        expect(manifest.tokens.colors.accent500).toBe('#ff0000');
        expect(manifest.tokens.colors.bgCanvas).toBe(voraCinema.tokens.colors.bgCanvas);
        expect(manifest.tokens.radii.md).toBe('20px');
        expect(manifest.tokens.radii.lg).toBe(voraCinema.tokens.radii.lg);
        expect(manifest.tokens.shadows).toEqual(voraCinema.tokens.shadows);
    });

    it('takes a background it does not set only from a parent it names', () => {
        expect(completeManifest(snow, voraAurora, assets).backgrounds?.loginCanvas).toBeUndefined();
        expect(completeManifest({ ...snow, extends: 'vora-aurora' }, voraAurora, assets).backgrounds?.loginCanvas)
            .toEqual(voraAurora.backgrounds?.loginCanvas);
    });

    it('still loads a template with the old layout settings', () => {
        const older = { ...snow, layout: { sidebar: 'rail', header: 'minimal', density: 'compact', card: 'flat' } } as PartialThemeManifest;
        applyTheme(completeManifest(older, voraCinema, assets));

        expect(document.documentElement.style.getPropertyValue('--vora-accent-500')).toBe('#ff0000');
        expect(document.documentElement.hasAttribute('data-vora-density')).toBe(false);
    });

    it('applies a template that only sets a few tokens, with its picture on its own server', () => {
        applyTheme(completeManifest(snow, voraCinema, assets));

        const style = document.documentElement.style;
        expect(style.getPropertyValue('--vora-bg-canvas-image')).toBe(`url("${assets}snow.jpg")`);
        expect(style.getPropertyValue('--vora-radius-md')).toBe('20px');
    });

    it.each([
        ['picture-holiday.jpg', undefined, '50% 80%'],
        ['picture-holiday.jpg', 'center', 'center'],
        ['snow.jpg', undefined, 'center'],
    ])('keeps the scenery of a holiday picture in view, unless the template says otherwise: %s, %s', (image, position, shown) => {
        applyTheme(completeManifest({ ...snow, backgrounds: { canvas: { image, position } } }, voraCinema, assets));

        const style = document.documentElement.style;
        expect(style.getPropertyValue('--vora-bg-canvas-image-position')).toBe(shown);
        expect(style.getPropertyValue('--vora-bg-title-page-image-position')).toBe(shown);
    });
});

describe('template backgrounds', () => {
    it.each(['src/layouts/MainLayout.tsx', 'src/layouts/AuthLayout.tsx', 'src/pages/Profile/ProfileSelectionPage.tsx', 'src/components/Common/PageErrorBoundary.tsx'])(
        '%s does not cover the picture with an inline background', file => {
            const wrappers = readFileSync(file, 'utf8').match(/<div[^>]*data-vora-client=""[^>]*>/g) ?? [];
            expect(wrappers.length).toBeGreaterThan(0);
            for (const wrapper of wrappers) expect(wrapper).not.toMatch(/background:/);
        });
});
