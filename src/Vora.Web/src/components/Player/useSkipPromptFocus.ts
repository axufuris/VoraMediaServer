import { useEffect, useRef, type RefObject } from 'react';

interface SkipPromptFocusOptions {
    // The prompt on screen (Skip Intro, Skip Credits, Skip commercial…), or
    // null while none is drawn.
    shownKey: string | null;
    // A panel or menu of the player is open: focus is left where it is.
    held: boolean;
    button: RefObject<HTMLElement | null>;
    // The player itself, where focus goes when the prompt leaves and the
    // control focused before it is gone or outside the player.
    home: RefObject<HTMLElement | null>;
}

const modalIsOpen = () => document.querySelector('[aria-modal="true"]') !== null;

function focusIsLost(): boolean {
    const active = document.activeElement;
    return active === null || active === document.body || !active.isConnected;
}

// A skip prompt takes focus as it appears, so one press of Enter or a remote's
// OK skips. Each prompt takes it once: moved off by the viewer, it is not taken
// back until the next prompt. When the prompt leaves with focus on it, focus
// goes back to the control that had it, or to the player, never to the page.
// The browser decides whether the focus shows, so a mouse viewer gets no ring.
export function useSkipPromptFocus({ shownKey, held, button, home }: SkipPromptFocusOptions) {
    const tookFocusFor = useRef<string | null>(null);
    const focusedBefore = useRef<HTMLElement | null>(null);

    useEffect(() => {
        if (shownKey === null) return;
        const element = button.current;
        const player = home.current;
        if (element && !held && !modalIsOpen() && tookFocusFor.current !== shownKey) {
            tookFocusFor.current = shownKey;
            const active = document.activeElement;
            if (active !== element) {
                focusedBefore.current = active instanceof HTMLElement && active !== document.body ? active : null;
            }
            element.focus({ preventScroll: true });
        }

        return () => {
            if (tookFocusFor.current !== shownKey || !focusIsLost()) return;
            if (!player) return;
            const previous = focusedBefore.current;
            const target = previous && previous.isConnected && player.contains(previous) ? previous : player;
            target.focus({ preventScroll: true });
        };
    }, [shownKey, held, button, home]);
}
