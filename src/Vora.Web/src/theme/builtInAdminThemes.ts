import { completeManifest } from './completeManifest';
import { voraDark } from './themes/voraDark';
import { voraLight } from './themes/voraLight';
import { voraOcean } from './themes/voraOcean';
import type { PartialThemeManifest, ThemeManifest } from './types';

export const DEFAULT_ADMIN_THEME = voraDark;

export const BUILT_IN_ADMIN_THEMES: ThemeManifest[] = [voraDark, voraLight, voraOcean];

export function findBuiltInAdminTheme(id: string | undefined): ThemeManifest | undefined {
    return BUILT_IN_ADMIN_THEMES.find(theme => theme.id === id);
}

/** Fills in what a custom theme leaves out, from the built-in one it names or from Vora Dark. */
export function completeCustomTheme(manifest: PartialThemeManifest, assetsBaseUrl: string): ThemeManifest {
    const parent = findBuiltInAdminTheme(manifest.extends) ?? DEFAULT_ADMIN_THEME;
    return completeManifest({ ...manifest, extends: parent.id }, parent, assetsBaseUrl);
}
