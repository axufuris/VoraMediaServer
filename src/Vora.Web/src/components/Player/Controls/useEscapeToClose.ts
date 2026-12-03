import { useEffect } from 'react';
import { isTypingTarget } from '../../../utils/playerKeys';

const modalIsOpen = () => document.querySelector('[aria-modal="true"]') !== null;

// Escape steps back out of a view laid over the player (the live guide), as
// Back does on the TV apps. A text field keeps its Escape, and an open modal
// is closed first by its own handler.
export function useEscapeToClose(enabled: boolean, onClose: () => void) {
    useEffect(() => {
        if (!enabled) return;
        const onKeyDown = (event: KeyboardEvent) => {
            if (event.key !== 'Escape' || event.defaultPrevented || modalIsOpen() || isTypingTarget(event.target)) return;
            event.preventDefault();
            onClose();
        };
        window.addEventListener('keydown', onKeyDown);
        return () => window.removeEventListener('keydown', onKeyDown);
    }, [enabled, onClose]);
}
