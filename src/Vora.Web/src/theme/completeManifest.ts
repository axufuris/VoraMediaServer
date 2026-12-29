import type { PartialThemeManifest, ThemeManifest } from './types';

export function completeManifest(manifest: PartialThemeManifest, parent: ThemeManifest, assetsBaseUrl: string): ThemeManifest {
    const own = manifest.tokens;
    const base = parent.tokens;
    return {
        ...manifest,
        tokens: {
            colors: { ...base.colors, ...own.colors },
            typography: { ...base.typography, ...own.typography },
            radii: { ...base.radii, ...own.radii },
            shadows: { ...base.shadows, ...own.shadows },
            motion: { ...base.motion, ...own.motion },
            layout: { ...base.layout, ...own.layout },
            misc: { ...base.misc, ...own.misc },
        },
        backgrounds: manifest.extends ? { ...parent.backgrounds, ...manifest.backgrounds } : manifest.backgrounds,
        layout: manifest.extends ? { ...parent.layout, ...manifest.layout } : manifest.layout,
        assetsBaseUrl,
    };
}
