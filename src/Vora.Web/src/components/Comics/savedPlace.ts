import type { ComicReadingState } from '../../api/Comics/comicService';

const SAVED = 'vora:comic-place-saved';

export const announceSavedComic = (state: ComicReadingState): void => {
    window.dispatchEvent(new CustomEvent<ComicReadingState>(SAVED, { detail: state }));
};

export const onSavedComic = (listener: (state: ComicReadingState) => void): (() => void) => {
    const onSaved = (event: Event) => { if (event instanceof CustomEvent) listener((event as CustomEvent<ComicReadingState>).detail); };
    window.addEventListener(SAVED, onSaved);
    return () => window.removeEventListener(SAVED, onSaved);
};
