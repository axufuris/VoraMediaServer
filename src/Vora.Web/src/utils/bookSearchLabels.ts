import type { BookListItem } from '../api/Books/bookService';
import type { ComicSearchResult, TaggedBookPersonSearchResult } from '../api/Discovery/searchService';
import { formatLength, isEbook } from './bookProgress';
import { issueCount } from './comicLabels';

type SearchedBook = Pick<BookListItem, 'format' | 'authors' | 'seriesName' | 'seriesPosition' | 'lengthSeconds'>;

export function bookSearchLines(book: SearchedBook): string[] {
    const series = book.seriesName && (book.seriesPosition != null ? `${book.seriesName} #${book.seriesPosition}` : book.seriesName);
    const detail = isEbook(book) ? series : book.lengthSeconds > 0 ? formatLength(book.lengthSeconds) : null;
    return [book.authors, detail].filter((line): line is string => !!line);
}

export function comicSearchLines(comic: Pick<ComicSearchResult, 'kind' | 'storyTitle' | 'year' | 'issues'>): string[] {
    const detail = comic.kind === 'Issue' ? comic.storyTitle ?? comic.year : [comic.year, comic.issues > 0 && issueCount(comic.issues)].filter(Boolean).join(' · ');
    return detail ? [`${detail}`] : [];
}

export const bookPersonPath = (person: Pick<TaggedBookPersonSearchResult, 'id' | 'name' | 'libraryId' | 'serverId'>): string =>
    `/server/${person.serverId}/library/${person.libraryId}?${new URLSearchParams({ person: person.id, name: person.name })}`;
