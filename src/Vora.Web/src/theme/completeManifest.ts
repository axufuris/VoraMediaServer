import type { PartialThemeManifest, TemplateStyle, ThemeManifest } from './types';

function completeStyle(own: TemplateStyle | undefined, parent: TemplateStyle | undefined): TemplateStyle {
    return {
        buttons: { ...parent?.buttons, ...own?.buttons },
        tabs: { ...parent?.tabs, ...own?.tabs },
        cards: { ...parent?.cards, ...own?.cards },
        rows: { ...parent?.rows, ...own?.rows },
        grids: { ...parent?.grids, ...own?.grids },
        fields: { ...parent?.fields, ...own?.fields },
        sidebar: { ...parent?.sidebar, ...own?.sidebar },
        topBar: { ...parent?.topBar, ...own?.topBar },
        page: { ...parent?.page, ...own?.page },
        navigation: { ...parent?.navigation, ...own?.navigation },
        surfaces: { ...parent?.surfaces, ...own?.surfaces },
        banner: { ...parent?.banner, ...own?.banner },
        logo: { ...parent?.logo, ...own?.logo },
    };
}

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
        style: manifest.extends ? completeStyle(manifest.style, parent.style) : manifest.style,
        assetsBaseUrl,
    };
}
