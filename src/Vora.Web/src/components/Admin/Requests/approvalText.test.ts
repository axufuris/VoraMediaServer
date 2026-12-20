import { describe, expect, it } from 'vitest';
import type { RequestApprovalRules } from '../../../api/Discovery/requestApprovalService';
import { copyRules, limitText, reasonLabel, sameRules, sizeSummary } from './approvalText';

const rules = (): RequestApprovalRules => ({
    autoApproveMovies: true,
    autoApproveShows: true,
    maxMissingEpisodes: { enabled: true, value: 100 },
    maxMissingSeasons: { enabled: true, value: 10 },
    maxEpisodesPerSeason: { enabled: true, value: 40 },
    includeSpecials: false,
    countExistingEpisodes: false,
    countQueuedEpisodes: false,
    requireApprovalForIncompleteMetadata: true,
    manualSeriesTypes: ['News', 'Talk Show', 'Video', 'Unknown'],
    manualGenreIds: [10763, 10766, 10767],
    manualStatuses: [],
});

describe('approval text', () => {
    it('names known reason codes and passes unknown ones through', () => {
        expect(reasonLabel('EPISODE_LIMIT_EXCEEDED')).toBe('Too many episodes');
        expect(reasonLabel('SOMETHING_NEW')).toBe('SOMETHING_NEW');
    });

    it('summarises a show size only when both counts are known', () => {
        expect(sizeSummary(236, 10)).toBe('236 episodes in 10 seasons');
        expect(sizeSummary(1, 1)).toBe('1 episode in 1 season');
        expect(sizeSummary(null, 3)).toBeNull();
    });

    it('shows a switched-off limit as Off', () => {
        expect(limitText({ enabled: false, value: 100 })).toBe('Off');
        expect(limitText({ enabled: true, value: 40 })).toBe('40');
    });

    it('compares rules by value, ignoring list order', () => {
        const a = rules();
        const b = copyRules(a);
        b.manualGenreIds = [10767, 10766, 10763];
        expect(sameRules(a, b)).toBe(true);

        b.maxMissingEpisodes.value = 101;
        expect(sameRules(a, b)).toBe(false);
        expect(a.maxMissingEpisodes.value).toBe(100);
    });
});
