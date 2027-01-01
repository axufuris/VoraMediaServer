import { useCallback, useEffect, useState } from 'react';
import { systemSettingsAdminService, type ServerSettings } from '../../../../api/System/systemSettingsAdminService';
import { serverVault } from '../../../../utils/serverVault';
import type { ShowNotice } from '../../Primitives/NoticeModal';

function renameInVault(name: string, serverId?: string) {
    const server = serverId ? serverVault.getServer(serverId) : serverVault.getActiveServer();
    if (server && name.trim()) serverVault.addOrUpdateServer({ ...server, name: name.trim() });
}

export interface ServerSettingsSectionProps {
    settings: ServerSettings;
    patch: (changes: Partial<ServerSettings>) => void;
    serverId?: string;
    showModal: ShowNotice;
}

export interface ServerSettingsForm {
    settings: ServerSettings | null;
    patch: (changes: Partial<ServerSettings>) => void;
    save: () => Promise<void>;
    isSaving: boolean;
    isDirty: boolean;
}

export function useServerSettingsForm(serverId: string | undefined, showModal: ShowNotice): ServerSettingsForm {
    const [settings, setSettings] = useState<ServerSettings | null>(null);
    const [changes, setChanges] = useState<Partial<ServerSettings>>({});
    const [isSaving, setIsSaving] = useState(false);

    useEffect(() => {
        let cancelled = false;
        systemSettingsAdminService.getServerSettings(serverId)
            .then(loaded => {
                if (cancelled) return;
                setSettings(loaded);
                setChanges({});
            })
            .catch(() => { if (!cancelled) showModal('Error', 'Failed to load server settings.', true); });
        return () => { cancelled = true; };
    }, [serverId, showModal]);

    const patch = useCallback((next: Partial<ServerSettings>) => {
        setSettings(current => current ? { ...current, ...next } : current);
        setChanges(current => ({ ...current, ...next }));
    }, []);

    const save = async () => {
        if (!settings) return;
        setIsSaving(true);
        try {
            const latest = await systemSettingsAdminService.getServerSettings(serverId);
            const next = { ...latest, ...changes };
            await systemSettingsAdminService.updateServerSettings(next, serverId);
            // Another server time zone moves the times nobody has set a zone for, so what is shown has to be read again.
            setSettings(await systemSettingsAdminService.getServerSettings(serverId).catch(() => next));
            setChanges({});
            if (changes.serverName !== undefined) renameInVault(changes.serverName, serverId);
            showModal('Saved', 'The settings are saved.');
        } catch {
            showModal('Error', 'Failed to save server settings.', true);
        } finally {
            setIsSaving(false);
        }
    };

    return { settings, patch, save, isSaving, isDirty: Object.keys(changes).length > 0 };
}
