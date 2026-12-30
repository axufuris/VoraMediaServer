import type { TemplateDevice, TemplateStyle, ThemeManifest } from '../../../theme/types';

/** The preview is the web page, so a TV's or tablet's own sizes stand in for the web ones. */
export function asSeenOn(manifest: ThemeManifest, device: TemplateDevice): ThemeManifest {
    const { rows, grids } = manifest.style ?? {};
    const style: TemplateStyle = {
        ...manifest.style,
        rows: { ...rows, devices: { ...rows?.devices, web: rows?.devices?.[device] } },
        grids: { ...grids, devices: { ...grids?.devices, web: grids?.devices?.[device] } },
    };
    return device === 'phone' || device === 'web' ? manifest : { ...manifest, style };
}
