import { describe, expect, it } from 'vitest';
import type { ComicIssueItem } from '../api/Comics/comicService';
import { madeUpIssue } from '../components/Comics/madeUpComics';
import { issueDetail, issueLabel, seriesFacts } from './comicLabels';

const named = (change: Partial<ComicIssueItem>) => madeUpIssue(1, { number: null, ...change });

describe('comic labels', () => {
    it.each<[Partial<ComicIssueItem>, string]>([
        [{ number: '12' }, '#12'],
        [{ number: '12', numberEnd: '14' }, '#12–14'],
        [{ kind: 'Chapter', number: '97.5' }, 'Chapter 97.5'],
        [{ kind: 'Volume', volumeNumber: 3 }, 'Vol. 3'],
        [{ kind: 'Volume', volumeNumber: 1, volumeNumberEnd: 3 }, 'Vol. 1–3'],
        [{ kind: 'Annual', number: '2' }, 'Annual #2'],
        [{ kind: 'Annual' }, 'Annual'],
        [{ kind: 'OneShot', storyTitle: 'Low Tide' }, 'Low Tide'],
        [{ kind: 'TradePaperback', storyTitle: 'Salt and Rope' }, 'Salt and Rope'],
    ])('names %o', (change, label) => {
        expect(issueLabel(named(change))).toBe(label);
    });

    it('puts the story under the number, then what the book is, then the cover year', () => {
        expect(issueDetail(named({ number: '1', storyTitle: 'Low Tide' }))).toBe('Low Tide');
        expect(issueDetail(named({ kind: 'Omnibus', isCollected: true, volumeNumber: 1 }))).toBe('Omnibus');
        expect(issueDetail(named({ number: '1', releaseDate: '2016-01-01' }))).toBe('2016');
        expect(issueDetail(named({ number: '1', releaseDate: null }))).toBeNull();
    });

    it('counts collected editions when a series has nothing else', () => {
        expect(seriesFacts({ startYear: 2016, issues: 1, collectedEditions: 4 })).toBe('2016 · 1 issue');
        expect(seriesFacts({ startYear: null, issues: 0, collectedEditions: 2 })).toBe('2 collected editions');
    });
});
