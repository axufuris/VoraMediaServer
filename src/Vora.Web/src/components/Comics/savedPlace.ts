import type { ComicReadingState } from '../../api/Comics/comicService';

const SAVED = 'vora:comic-place-saved';

export const announceSavedComic = (state: ComicReadingState): void => {
    window.dispatchEvent(new CustomEvent<ComicReadingState>(SAVED, { detail: state }));
};

export const onSavedComic = (listener: () => void): (() => void) => {
    window.addEventListener(SAVED, listener);
    return () => window.removeEventListener(SAVED, listener);
};
