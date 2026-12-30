import { voraAurora } from './clientTemplates/voraAurora';
import { voraCinema } from './clientTemplates/voraCinema';
import { voraNoir } from './clientTemplates/voraNoir';
import { voraVelvet } from './clientTemplates/voraVelvet';
import { completeManifest } from './completeManifest';
import type { PartialThemeManifest, ThemeManifest } from './types';

export const DEFAULT_CLIENT_TEMPLATE = voraCinema;
export const BUILT_IN_CLIENT_TEMPLATES: ThemeManifest[] = [voraCinema, voraNoir, voraVelvet, voraAurora];

export function findBuiltInTemplate(id: string | null | undefined): ThemeManifest | undefined {
    return BUILT_IN_CLIENT_TEMPLATES.find(template => template.id === id);
}

/** Fills in what a custom template leaves out, from the built-in one it names or from Vora Cinema. */
export function completeCustomTemplate(manifest: PartialThemeManifest, assetsBaseUrl: string): ThemeManifest {
    return completeManifest(manifest, findBuiltInTemplate(manifest.extends) ?? DEFAULT_CLIENT_TEMPLATE, assetsBaseUrl);
}
