import { useEffect, useId, useLayoutEffect, useRef, type RefObject } from 'react';
import { isUnderFullPlayer } from '../utils/playerLayer';

interface OpenModal {
    id: string;
    card: HTMLElement;
}

const openModals: OpenModal[] = [];

function addOpenModal(modal: OpenModal) {
    const firstInside = openModals.findIndex(open => modal.card.contains(open.card));
    if (firstInside === -1) openModals.push(modal);
    else openModals.splice(firstInside, 0, modal);
}

function removeOpenModal(id: string) {
    const at = openModals.findIndex(open => open.id === id);
    if (at !== -1) openModals.splice(at, 1);
}

function topModalId(): string | null {
    for (let i = openModals.length - 1; i >= 0; i--) {
        if (!isUnderFullPlayer(openModals[i].card)) return openModals[i].id;
    }
    return null;
}

export function useModalEscape(cardRef: RefObject<HTMLElement | null>, open: boolean, onEscape: () => void, answersEscape = true) {
    const id = useId();
    const escapeRef = useRef(onEscape);

    useEffect(() => {
        escapeRef.current = onEscape;
    }, [onEscape]);

    useLayoutEffect(() => {
        const card = cardRef.current;
        if (!open || !card) return;
        addOpenModal({ id, card });
        return () => removeOpenModal(id);
    }, [cardRef, open, id]);

    useEffect(() => {
        if (!open || !answersEscape) return;
        const onKeyDown = (e: KeyboardEvent) => {
            if (e.key !== 'Escape' || e.defaultPrevented) return;
            if (topModalId() !== id) return;
            e.preventDefault();
            escapeRef.current();
        };
        window.addEventListener('keydown', onKeyDown);
        return () => window.removeEventListener('keydown', onKeyDown);
    }, [open, answersEscape, id]);
}
