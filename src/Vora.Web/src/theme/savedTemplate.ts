import type { PartialThemeManifest } from './types';

export interface SavedTemplate {
    id: string;
    revision: string;
    manifest: PartialThemeManifest;
}

function copiesIn(storageKey: string) {
    const readAll = (): Record<string, SavedTemplate> => {
        try {
            const saved: unknown = JSON.parse(localStorage.getItem(storageKey) ?? '{}');
            return saved && typeof saved === 'object' ? saved as Record<string, SavedTemplate> : {};
        } catch {
            return {};
        }
    };

    return {
        /**
         * The custom one this browser last showed for a server, so it is on screen before the server answers.
         * Kept per server, because two servers can use the same id. A copy that is gone is downloaded again.
         */
        read(serverKey: string, id: string): SavedTemplate | null {
            const saved = readAll()[serverKey];
            return saved?.id === id && saved.revision && saved.manifest?.tokens?.colors ? saved : null;
        },
        save(serverKey: string, template: SavedTemplate): void {
            try {
                localStorage.setItem(storageKey, JSON.stringify({ ...readAll(), [serverKey]: template }));
            } catch {
                // full or turned off: it is downloaded next time
            }
        },
    };
}

export const { read: readSavedTemplate, save: saveTemplate } = copiesIn('vora_client_template_copies');
export const { read: readSavedAdminTheme, save: saveAdminTheme } = copiesIn('vora_admin_theme_copies');
