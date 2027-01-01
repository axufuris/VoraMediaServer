import type { ComicIssueDetails, ComicIssueItem, ComicReadingState, ComicSeriesDetails, ComicSeriesItem } from '../../api/Comics/comicService';

export const madeUpIssue = (number: number, change: Partial<ComicIssueItem> = {}): ComicIssueItem => ({
    id: `i${number}`, libraryId: 'lib-1', seriesId: 's1', seriesTitle: 'Harbor Watch', runId: 'r1', kind: 'Issue', isCollected: false,
    title: `Harbor Watch #${number}`, number: `${number}`, releaseDate: '2016-05-04', readingOrder: number - 1,
    pageCount: 22, pageIndex: 0, progress: 0, isFinished: false, addedAt: '2026-12-01T00:00:00Z', ...change,
});

export const madeUpSeries = (change: Partial<ComicSeriesItem> = {}): ComicSeriesItem => ({
    id: 's1', libraryId: 'lib-1', title: 'Harbor Watch', startYear: 2016, publisher: 'Gull Press', issues: 42, collectedEditions: 0, unread: 42, addedAt: '2026-12-01T00:00:00Z', ...change,
});

export const madeUpSeriesDetails = (change: Partial<ComicSeriesDetails> = {}): ComicSeriesDetails => ({
    ...madeUpSeries(), direction: 'LeftToRight', people: [], topics: [],
    runs: [{ id: 'r1', title: 'Vol. 1 (2016)', issues: 42, unread: 42 }],
    upNext: { kind: 'Start', issue: madeUpIssue(1) }, ...change,
});

export const madeUpState = (change: Partial<ComicReadingState> = {}): ComicReadingState => ({
    issueId: 'i1', pageIndex: 0, progress: 0, isFinished: false, timesFinished: 0, ...change,
});

export const madeUpIssueDetails = (number: number, change: Partial<ComicIssueDetails> = {}): ComicIssueDetails => ({
    ...madeUpIssue(number), direction: 'LeftToRight', people: [], topics: [], versions: [{ id: 'v1', format: 'cbz', sizeBytes: 1000 }], state: madeUpState({ issueId: `i${number}` }), ...change,
});
