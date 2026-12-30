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

/** Whether the menu is open before anyone touches it. */
export function menuStartsOpen(manifest: ThemeManifest, device: TemplateDevice): boolean {
    return device === 'web' && manifest.style?.navigation?.size !== 'icons';
}
