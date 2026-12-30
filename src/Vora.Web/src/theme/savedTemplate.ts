import type { PartialThemeManifest } from './types';

const STORAGE_KEY = 'vora_client_template_copies';

export interface SavedTemplate {
    id: string;
    revision: string;
    manifest: PartialThemeManifest;
}

function readAll(): Record<string, SavedTemplate> {
    try {
        const saved: unknown = JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '{}');
        return saved && typeof saved === 'object' ? saved as Record<string, SavedTemplate> : {};
    } catch {
        return {};
    }
}

/**
 * The custom template this browser last showed for a server, so it is on screen before the server answers.
 * Kept per server, because two servers can use the same id. A copy that is gone is downloaded again.
 */
export function readSavedTemplate(serverKey: string, id: string): SavedTemplate | null {
    const saved = readAll()[serverKey];
    return saved?.id === id && saved.revision && saved.manifest?.tokens?.colors ? saved : null;
}

export function saveTemplate(serverKey: string, template: SavedTemplate): void {
    try {
        localStorage.setItem(STORAGE_KEY, JSON.stringify({ ...readAll(), [serverKey]: template }));
    } catch {
        // full or turned off: the template is downloaded next time
    }
}
