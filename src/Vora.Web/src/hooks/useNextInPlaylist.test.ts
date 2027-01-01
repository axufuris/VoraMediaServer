import { describe, expect, it } from 'vitest';
import type { PlaylistItemVM } from '../api/Collections/playlistService';
import { madeUpIssue } from '../components/Comics/madeUpComics';
import { nextUnfinished } from './useNextInPlaylist';

const issue = (number: number, isFinished = false) =>
    ({ id: `p${number}`, mediaItemId: `i${number}`, title: '', isPlayed: false, comicIssue: madeUpIssue(number, { isFinished }) } as PlaylistItemVM);

describe('what comes next in a playlist', () => {
    it('is the next title that is not finished', () => {
        expect(nextUnfinished([issue(1), issue(2, true), issue(3)], 'i1')?.id).toBe('i3');
    });

    it('is nothing after the last one or for a title that is not in it', () => {
        expect(nextUnfinished([issue(1), issue(2)], 'i2')).toBeNull();
        expect(nextUnfinished([issue(1)], 'other')).toBeNull();
    });
});
