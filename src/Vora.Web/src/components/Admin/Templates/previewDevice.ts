import type { TemplateDevice, TemplateStyle, ThemeManifest } from '../../../theme/types';

/** The preview is the web page, so another device's own sizes stand in for the web ones. Only a TV follows the menu settings. */
export function asSeenOn(manifest: ThemeManifest, device: TemplateDevice): ThemeManifest {
    if (device === 'web') return manifest;
    const { rows, grids, navigation } = manifest.style ?? {};
    const style: TemplateStyle = {
        ...manifest.style,
        navigation: device === 'tv' ? navigation : undefined,
        rows: { ...rows, devices: { ...rows?.devices, web: rows?.devices?.[device] } },
        grids: { ...grids, devices: { ...grids?.devices, web: grids?.devices?.[device] } },
    };
    return { ...manifest, style };
}

/** Whether the menu is out of sight until someone goes to it. */
export function menuHides(manifest: ThemeManifest): boolean {
    return manifest.style?.navigation?.autoHide === true;
}

/** Whether the menu is only its icons until someone goes to it, and then opens over the page. */
export function menuShrinks(manifest: ThemeManifest): boolean {
    const navigation = manifest.style?.navigation;
    return navigation?.autoCollapse === true && !menuHides(manifest) && navigation.size !== 'icons';
}

/** A menu of icons only never opens, but one that hides still comes out. Pass what `asSeenOn` gives: a phone or tablet drawer ignores the setting. */
export function menuCanOpen(manifest: ThemeManifest): boolean {
    return menuHides(manifest) || manifest.style?.navigation?.size !== 'icons';
}

/** Whether the menu is open before anyone touches it. */
export function menuStartsOpen(manifest: ThemeManifest, device: TemplateDevice): boolean {
    return device === 'web' && menuCanOpen(manifest) && !menuHides(manifest) && !menuShrinks(manifest);
}

// The TV app's own widths (52 and 200 dp) on a preview 1280 wide.
const TV_ICONS_WIDTH = 69;
const TV_NAMES_WIDTH = 267;
const WEB_ICONS_WIDTH = 72;
const WEB_NAMES_WIDTH = 256;
const FLOATING_GAP = 12;

/** The TV menu at rest. */
export function tvMenuWidth(manifest: ThemeManifest): number {
    return manifest.style?.navigation?.size === 'full' && !menuShrinks(manifest) ? TV_NAMES_WIDTH : TV_ICONS_WIDTH;
}

/** How much of the left of the page the menu takes, in pixels. */
export function menuStrip(manifest: ThemeManifest, device: TemplateDevice, isOpen: boolean): number {
    if (menuHides(manifest)) return 0;
    const width = device === 'tv' ? tvMenuWidth(manifest) : isOpen && !menuShrinks(manifest) ? WEB_NAMES_WIDTH : WEB_ICONS_WIDTH;
    return width + (manifest.style?.navigation?.placement === 'floating' ? FLOATING_GAP : 0);
}
