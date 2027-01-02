import { useCallback, useMemo } from 'react';
import { useNavigate } from 'react-router-dom';
import { tokenClaimsForServer } from '../../api/client';
import { useDialog } from '../../dialogs';
import { serverVault } from '../../utils/serverVault';
import { isTrueClaim } from '../../utils/storageKeys';
import { resolveAdminPath } from '../Admin/Shell/adminNavData';

export interface AloudMissing {
    text: boolean;
    voice: boolean;
}

/** Tells an admin what to download before anything can be read aloud. Undefined for everybody else. */
export function useAloudHint(serverId?: string): ((missing: AloudMissing) => void) | undefined {
    const dialog = useDialog();
    const navigate = useNavigate();
    const isAdmin = useMemo(() => isTrueClaim(tokenClaimsForServer(serverId ?? (serverVault.getActiveServerId() || undefined))?.isAdmin), [serverId]);
    const tell = useCallback(async ({ text, voice }: AloudMissing) => {
        const files = [text && '“Comics read aloud”', voice && "“Vora's voices”"].filter(Boolean);
        const goes = await dialog.confirm({
            title: 'Read aloud needs a download',
            message: `Download ${files.join(' and ')} on the Read-Along page in Admin.`,
            confirmText: 'Open Read-Along',
            cancelText: 'Not now',
        });
        if (goes) void navigate(resolveAdminPath('/admin/read-along', serverId));
    }, [dialog, navigate, serverId]);
    return isAdmin ? missing => void tell(missing) : undefined;
}
