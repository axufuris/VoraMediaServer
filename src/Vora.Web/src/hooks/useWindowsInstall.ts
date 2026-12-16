import { useEffect, useState } from 'react';
import { versionService } from '../api/System/versionService';

export function useWindowsInstall(serverId?: string): boolean {
    const [windowsInstall, setWindowsInstall] = useState(false);

    useEffect(() => {
        let live = true;
        versionService.getVersion(serverId)
            .then(version => { if (live) setWindowsInstall(version.windowsInstall === true); })
            .catch(() => { if (live) setWindowsInstall(false); });
        return () => { live = false; };
    }, [serverId]);

    return windowsInstall;
}
