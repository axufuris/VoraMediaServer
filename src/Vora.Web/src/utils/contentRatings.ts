import { AGE_RATINGS } from './bookProgress';

export const MOVIE_RATINGS = ['G', 'PG', 'PG-13', 'R', 'NC-17'] as const;
export const TV_RATINGS = ['TV-Y', 'TV-Y7', 'TV-G', 'TV-PG', 'TV-14', 'TV-MA'] as const;

export type RatingScale = 'movie' | 'tv' | 'book';

const STANDARD: Record<RatingScale, readonly string[]> = { movie: MOVIE_RATINGS, tv: TV_RATINGS, book: AGE_RATINGS };

export function ratingScaleFor(itemType: string | undefined): RatingScale {
    return itemType === 'TvShow' || itemType === 'Season' || itemType === 'Episode' ? 'tv' : 'movie';
}

export function ratingChoices(scale: RatingScale, current: string | null | undefined): string[] {
    const standard = STANDARD[scale];
    const kept = current?.trim();
    return kept && !standard.includes(kept) ? [...standard, kept] : [...standard];
}
