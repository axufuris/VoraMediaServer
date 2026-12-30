import { useCallback, useState } from 'react';
import { StorageKeys } from '../../utils/storageKeys';

const readCollapsed = (): boolean | null => {
    try {
        const saved = localStorage.getItem(StorageKeys.sidebarCollapsed);
        return saved === null ? null : saved === 'true';
    } catch {
        return null;
    }
};

const saveCollapsed = (collapsed: boolean) => {
    try {
        localStorage.setItem(StorageKeys.sidebarCollapsed, String(collapsed));
    } catch {
        return;
    }
};

// Whether the client sidebar is folded down to its icons on a tablet or wider
// screen. Remembered per browser, like the other layout choices; a phone always
// opens the full menu from its drawer, whatever is saved here. Until someone
// folds or opens it, the template decides.
export function useSidebarCollapsed(byDefault = false): [boolean, () => void] {
    const [chosen, setChosen] = useState(readCollapsed);
    const collapsed = chosen ?? byDefault;

    const toggle = useCallback(() => {
        saveCollapsed(!collapsed);
        setChosen(!collapsed);
    }, [collapsed]);

    return [collapsed, toggle];
}
