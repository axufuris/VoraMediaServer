import { useLayoutEffect, type RefObject } from 'react';
import { usePlayerCoversPage } from '../contexts/playerCover';
import { isUnderFullPlayer } from '../utils/playerLayer';

export function useInertUnderFullPlayer(dialogRef: RefObject<HTMLElement | null>, layerRef: RefObject<HTMLElement | null>, shown = true) {
    const covered = usePlayerCoversPage();

    useLayoutEffect(() => {
        const dialog = dialogRef.current;
        if (!shown || !dialog) return;
        const under = covered && isUnderFullPlayer(dialog);
        (layerRef.current ?? dialog).toggleAttribute('inert', under);
        if (under) dialog.removeAttribute('aria-modal');
        else dialog.setAttribute('aria-modal', 'true');
    }, [dialogRef, layerRef, shown, covered]);
}
