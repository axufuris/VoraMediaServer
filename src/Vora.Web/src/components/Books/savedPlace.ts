import type { ReadingState } from '../../api/Books/bookService';

const SAVED = 'vora:book-place-saved';

interface SavedPlace {
    state: ReadingState;
    serverId?: string;
}

export const announceSavedPlace = (saved: SavedPlace): void => {
    window.dispatchEvent(new CustomEvent<SavedPlace>(SAVED, { detail: saved }));
};

export const onSavedPlace = (listener: (saved: SavedPlace) => void): (() => void) => {
    const handle = (event: Event) => { listener((event as CustomEvent<SavedPlace>).detail); };
    window.addEventListener(SAVED, handle);
    return () => window.removeEventListener(SAVED, handle);
};
