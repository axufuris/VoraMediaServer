import type { BookChapter, BookFormat, BookListItem } from '../api/Books/bookService';
import type { PosterCaptionItem } from './posterCaption';

export const AGE_RATINGS = ['All Ages', 'Kids 7+', 'Kids 10+', 'Teen 13+', 'Mature 17+', 'Adult 18+'] as const;

export const MIN_SPEED = 0.5;
export const MAX_SPEED = 3;
export const SPEED_STEP = 0.05;
export const SPEED_CHOICES: readonly number[] = [0.75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3];

export const clampSpeed = (speed: number): number => {
    if (!Number.isFinite(speed)) return 1;
    return Math.min(MAX_SPEED, Math.max(MIN_SPEED, Math.round(speed * 100) / 100));
};

export const speedLabel = (speed: number): string => `${Number(speed.toFixed(2))}×`;

export const bookCaption = (book: Pick<BookListItem, 'title' | 'authors'>): PosterCaptionItem =>
    ({ type: 'Audiobook', title: book.title, authorName: book.authors });

type Progress = Pick<BookListItem, 'positionSeconds' | 'isFinished'> & { progress?: number; format?: BookFormat };

export const isEbook = (book: { format?: BookFormat }): boolean => book.format === 'EBook';

export const bookCount = (books: number): string => `${books.toLocaleString()} ${books === 1 ? 'book' : 'books'}`;

export const coverShape = (format: BookFormat | 'Comic' | undefined): 'poster' | 'square' => (format === 'EBook' || format === 'Comic' ? 'poster' : 'square');

export const hasStarted = (book: Progress): boolean => !book.isFinished && (book.positionSeconds > 0 || (book.progress ?? 0) > 0);

export const bookProgressPercent = (book: Progress): number | undefined =>
    hasStarted(book) ? Math.max(1, (book.progress ?? 0) * 100) : undefined;

export function startLabel(book: Progress): string {
    if (isEbook(book)) return book.isFinished ? 'Read again' : hasStarted(book) ? 'Continue reading' : 'Read';
    return book.isFinished ? 'Listen again' : hasStarted(book) ? 'Continue' : 'Listen';
}

export function formatLength(seconds: number): string {
    const minutes = Math.max(0, Math.round(seconds / 60));
    if (minutes < 1) return 'under 1 min';
    const hours = Math.floor(minutes / 60);
    const rest = minutes % 60;
    if (hours === 0) return `${rest} min`;
    return rest === 0 ? `${hours} hr` : `${hours} hr ${rest} min`;
}

export const timeLeftLabel = (seconds: number): string => `${formatLength(seconds)} left`;

export function chapterAt(chapters: BookChapter[], seconds: number): BookChapter | undefined {
    let found: BookChapter | undefined = chapters[0];
    for (const chapter of chapters) {
        if (chapter.startSeconds > seconds + 0.01) break;
        found = chapter;
    }
    return found;
}

const SECOND = 1000;
const MINUTE = 60 * SECOND;
const HOUR = 60 * MINUTE;

export function rewindAfterPause(pausedMs: number): number {
    if (pausedMs < 10 * SECOND) return 0;
    if (pausedMs < 5 * MINUTE) return 3;
    if (pausedMs < HOUR) return 10;
    if (pausedMs < 24 * HOUR) return 20;
    return 30;
}

export function resumeAfterPause(position: number, pausedMs: number, chapters: BookChapter[]): number {
    const start = chapterAt(chapters, position)?.startSeconds ?? 0;
    return Math.max(Math.min(start, position), position - rewindAfterPause(pausedMs));
}
