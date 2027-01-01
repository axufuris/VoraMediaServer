import type { EditedKind, ReadingEdits } from '../../../api/Books/readingEditService';

export type FieldShape = 'line' | 'text' | 'date' | 'number' | 'list' | 'rating' | 'direction';

export interface ReadingField {
    key: string;
    label: string;
    lock: string;
    shape: FieldShape;
    wide?: boolean;
    role?: string;
}

export type Draft = Record<string, string>;

const TITLE: ReadingField = { key: 'title', label: 'Title', lock: 'Title', shape: 'line', wide: true };
const SORT_TITLE: ReadingField = { key: 'sortTitle', label: 'Sort title', lock: 'SortTitle', shape: 'line' };
const PUBLISHER: ReadingField = { key: 'publisher', label: 'Publisher', lock: 'Publisher', shape: 'line' };
const DATE: ReadingField = { key: 'releaseDate', label: 'Release date', lock: 'ReleaseDate', shape: 'date' };
const RATING: ReadingField = { key: 'ageRating', label: 'Age rating', lock: 'ContentRating', shape: 'rating' };
const DIRECTION: ReadingField = { key: 'direction', label: 'Reading direction', lock: 'Direction', shape: 'direction' };
const OVERVIEW: ReadingField = { key: 'overview', label: 'Description', lock: 'Overview', shape: 'text', wide: true };

const CREDITS: readonly (readonly [role: string, label: string])[] = [
    ['Writer', 'Writers'], ['Penciller', 'Pencillers'], ['Inker', 'Inkers'], ['Colorist', 'Colorists'],
    ['Letterer', 'Letterers'], ['CoverArtist', 'Cover artists'], ['Editor', 'Editors'], ['Translator', 'Translators'],
];

const FIELDS: Record<EditedKind, readonly ReadingField[]> = {
    book: [
        TITLE,
        { key: 'subtitle', label: 'Subtitle', lock: 'Subtitle', shape: 'line' },
        SORT_TITLE,
        { key: 'authors', label: 'Authors', lock: 'Cast', shape: 'list' },
        { key: 'narrators', label: 'Narrators', lock: 'Cast', shape: 'list' },
        { key: 'seriesName', label: 'Series', lock: 'Series', shape: 'line' },
        { key: 'seriesPosition', label: 'Number in the series', lock: 'Series', shape: 'number' },
        PUBLISHER,
        DATE,
        { key: 'language', label: 'Language', lock: 'Language', shape: 'line' },
        RATING,
        { key: 'genres', label: 'Genres', lock: 'GenreNames', shape: 'list', wide: true },
        OVERVIEW,
    ],
    comicSeries: [TITLE, SORT_TITLE, PUBLISHER, DATE, RATING, DIRECTION, OVERVIEW],
    comicIssue: [
        TITLE,
        { key: 'storyTitle', label: 'Story title', lock: 'StoryTitle', shape: 'line' },
        SORT_TITLE,
        PUBLISHER,
        DATE,
        RATING,
        DIRECTION,
        ...CREDITS.map(([role, label]): ReadingField => ({ key: `credit:${role}`, label, lock: 'Cast', shape: 'list', role })),
        { key: 'genres', label: 'Genres', lock: 'Keywords', shape: 'list', wide: true },
        OVERVIEW,
    ],
};

export const fieldsOf = (kind: EditedKind): readonly ReadingField[] => FIELDS[kind];

const lines = (values: string[] | undefined) => (values ?? []).join('\n');
const listed = (text: string) => text.split('\n').map(line => line.trim()).filter(Boolean);
const orNull = (text: string) => text.trim() || null;

export function draftOf(edits: ReadingEdits): Draft {
    return {
        title: edits.title,
        sortTitle: edits.sortTitle ?? '',
        subtitle: edits.subtitle ?? '',
        overview: edits.overview ?? '',
        authors: lines(edits.authors),
        narrators: lines(edits.narrators),
        seriesName: edits.seriesName ?? '',
        seriesPosition: edits.seriesPosition?.toString() ?? '',
        publisher: edits.publisher ?? '',
        releaseDate: edits.releaseDate ?? '',
        language: edits.language ?? '',
        ageRating: edits.ageRating ?? '',
        genres: lines(edits.genres),
        storyTitle: edits.storyTitle ?? '',
        direction: edits.direction ?? '',
        coverUrl: edits.coverUrl ?? '',
        ...Object.fromEntries((edits.credits ?? []).map(credit => [`credit:${credit.role}`, lines(credit.names)])),
    };
}

export function editsFrom(draft: Draft, lockedFields: string[]): ReadingEdits {
    return {
        title: draft.title.trim(),
        sortTitle: orNull(draft.sortTitle),
        subtitle: orNull(draft.subtitle),
        overview: orNull(draft.overview),
        authors: listed(draft.authors),
        narrators: listed(draft.narrators),
        seriesName: orNull(draft.seriesName),
        seriesPosition: draft.seriesPosition.trim() === '' ? null : Number(draft.seriesPosition),
        publisher: orNull(draft.publisher),
        releaseDate: orNull(draft.releaseDate),
        language: orNull(draft.language),
        ageRating: orNull(draft.ageRating),
        genres: listed(draft.genres),
        storyTitle: orNull(draft.storyTitle),
        direction: draft.direction === 'LeftToRight' || draft.direction === 'RightToLeft' ? draft.direction : null,
        coverUrl: orNull(draft.coverUrl),
        credits: CREDITS.map(([role]) => ({ role, names: listed(draft[`credit:${role}`] ?? '') })),
        lockedFields,
    };
}
