import type { ComicIssueItem, ComicIssueKind, ComicSeriesItem, ComicUpNextKind } from '../api/Comics/comicService';
import { yearOf } from './serverTime';

const count = (many: number, one: string, more = `${one}s`): string => `${many.toLocaleString()} ${many === 1 ? one : more}`;

export const issueCount = (issues: number): string => count(issues, 'issue');
export const seriesCount = (series: number): string => count(series, 'series', 'series');

export const seriesSize = (series: Pick<ComicSeriesItem, 'issues' | 'collectedEditions'>): string =>
    series.issues === 0 && series.collectedEditions > 0 ? count(series.collectedEditions, 'collected edition') : issueCount(series.issues);

export const seriesFacts = (series: Pick<ComicSeriesItem, 'startYear' | 'issues' | 'collectedEditions'>): string =>
    [series.startYear, seriesSize(series)].filter(Boolean).join(' · ');

const range = (first: string | number, last?: string | number | null): string => (last != null && last !== first ? `${first}–${last}` : `${first}`);

const KIND_LABELS: Record<ComicIssueKind, string> = {
    Issue: 'Issue',
    Chapter: 'Chapter',
    Annual: 'Annual',
    Special: 'Special',
    OneShot: 'One-shot',
    Volume: 'Volume',
    TradePaperback: 'Trade paperback',
    Hardcover: 'Hardcover',
    Omnibus: 'Omnibus',
    GraphicNovel: 'Graphic novel',
};

type Named = Pick<ComicIssueItem, 'kind' | 'isCollected' | 'title' | 'number' | 'numberEnd' | 'volumeNumber' | 'volumeNumberEnd' | 'storyTitle'>;

export function issueLabel(issue: Named): string {
    const number = issue.number ? range(issue.number, issue.numberEnd) : null;
    const volume = issue.volumeNumber != null ? `Vol. ${range(issue.volumeNumber, issue.volumeNumberEnd)}` : null;
    if (issue.kind === 'Issue') return number ? `#${number}` : issue.storyTitle ?? issue.title;
    if (issue.kind === 'Chapter') return number ? `Chapter ${number}` : issue.title;
    if (issue.kind === 'Annual' || issue.kind === 'Special') return number ? `${KIND_LABELS[issue.kind]} #${number}` : KIND_LABELS[issue.kind];
    if (issue.kind === 'OneShot') return issue.storyTitle ?? KIND_LABELS.OneShot;
    return volume ?? (number ? `#${number}` : issue.storyTitle ?? issue.title);
}

export function issueDetail(issue: Named & Pick<ComicIssueItem, 'releaseDate'>): string | null {
    const story = issue.storyTitle && issue.storyTitle !== issueLabel(issue) ? issue.storyTitle : null;
    return story ?? (issue.isCollected ? KIND_LABELS[issue.kind] : null) ?? yearOf(issue.releaseDate)?.toString() ?? null;
}

export const issueStarted = (issue: Pick<ComicIssueItem, 'progress' | 'isFinished'>): boolean => !issue.isFinished && issue.progress > 0;

export const issueProgressPercent = (issue: Pick<ComicIssueItem, 'progress' | 'isFinished'>): number | undefined =>
    issueStarted(issue) ? Math.max(1, issue.progress * 100) : undefined;

export const readLabel = (issue: Pick<ComicIssueItem, 'progress' | 'isFinished'>): string =>
    issue.isFinished ? 'Read again' : issueStarted(issue) ? 'Continue reading' : 'Read';

export const pagePlace = (issue: Pick<ComicIssueItem, 'pageIndex' | 'pageCount'>): string => `Page ${issue.pageIndex + 1} of ${issue.pageCount}`;

export const UP_NEXT_LABELS: Record<ComicUpNextKind, string> = {
    Start: 'Read',
    Continue: 'Continue reading',
    Next: 'Read next issue',
    ReadAgain: 'Read again',
};
