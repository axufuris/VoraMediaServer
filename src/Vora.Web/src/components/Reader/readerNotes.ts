import type { Annotation } from '../../api/Books/annotationService';
import type { ContentsEntry } from '../../reader/bookMap';
import { withoutFragment, type ReadingLocator } from '../../reader/readingTypes';

const SAME_PLACE = 0.002;

export interface PlacedNote {
    note: Annotation;
    place: ReadingLocator;
}

export function savedPlace(locator: string | null | undefined): ReadingLocator | undefined {
    try {
        const place = JSON.parse(locator ?? 'null') as ReadingLocator | null;
        return place?.href ? { ...place, locations: place.locations ?? {} } : undefined;
    } catch {
        return undefined;
    }
}

const through = ({ place }: PlacedNote): number => place.locations.totalProgression ?? 0;

export const placedNotes = (notes: Annotation[]): PlacedNote[] => notes
    .flatMap(note => {
        const place = savedPlace(note.locator);
        return place ? [{ note, place }] : [];
    })
    .sort((one, other) => through(one) - through(other));

export const bookmarkAt = (notes: PlacedNote[], here: ReadingLocator | undefined): Annotation | undefined => here && notes.find(({ note, place }) =>
    note.kind === 'Bookmark'
    && withoutFragment(place.href) === withoutFragment(here.href)
    && Math.abs((place.locations.progression ?? 0) - (here.locations.progression ?? 0)) < SAME_PLACE)?.note;

export const chapterOf = (place: ReadingLocator, contents: ContentsEntry[]): string | undefined => {
    if (place.title) return place.title;
    const at = place.locations.totalProgression;
    const same = contents.filter(entry => withoutFragment(entry.href) === withoutFragment(place.href));
    return (same.filter(entry => entry.at !== undefined && entry.at <= (place.locations.progression ?? 0)).pop() ?? same[0] ?? (at === undefined ? undefined : contents.filter(entry => entry.start <= at).pop()))?.title;
};
