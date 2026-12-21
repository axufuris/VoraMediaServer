import { describe, it, expect } from 'vitest';
import { episodeCode, seasonEpisodeLabel, seasonName } from './seasonLabel';
import { posterCaption } from './posterCaption';

describe('seasonEpisodeLabel', () => {
    it('calls season 0 Specials, never S0', () => {
        expect(seasonEpisodeLabel(0, 1)).toBe('Specials E1');
        expect(seasonEpisodeLabel(0, 1, { separator: ' · ' })).toBe('Specials · E1');
    });

    it('keeps S1 E5 for a regular season, with a range when there is one', () => {
        expect(seasonEpisodeLabel(1, 5)).toBe('S1 E5');
        expect(seasonEpisodeLabel(1, 5, { endEpisodeNumber: 6 })).toBe('S1 E5-E6');
        expect(seasonEpisodeLabel(1, 5, { endEpisodeNumber: 5 })).toBe('S1 E5');
    });

    it('labels a special under a poster as Specials', () => {
        const caption = posterCaption({ type: 'Episode', title: 'Hard Laughs Featurette', tvShowTitle: 'Titus', seasonNumber: 0, episodeNumber: 1 });

        expect(caption.lines).toEqual(['Hard Laughs Featurette', 'Specials · E1']);
    });

    it('captions a two-episode file with both numbers under a poster', () => {
        const caption = posterCaption({ type: 'Episode', title: 'Abner Come Home / Pigs Is Pigs', tvShowTitle: 'Green Acres', seasonNumber: 3, episodeNumber: 32, endEpisodeNumber: 33 });

        expect(caption.lines).toEqual(['Abner Come Home / Pigs Is Pigs', 'S3 · E32-E33']);
    });
});

describe('episodeCode', () => {
    it('pads the season and episode, and adds the last episode of a range', () => {
        expect(episodeCode(1, 5)).toBe('S01E05');
        expect(episodeCode(3, 32, 33)).toBe('S03E32-E33');
        expect(episodeCode(3, 32, 32)).toBe('S03E32');
        expect(episodeCode(3, 32, null)).toBe('S03E32');
    });
});

describe('seasonName', () => {
    it('names season 0 Specials when it only has a numbered name or none', () => {
        expect(seasonName(0, 'Season 0')).toBe('Specials');
        expect(seasonName(0, null)).toBe('Specials');
        expect(seasonName(0, 'Behind the Scenes')).toBe('Behind the Scenes');
    });

    it("keeps any other season's name, or numbers it", () => {
        expect(seasonName(1, 'Season 1')).toBe('Season 1');
        expect(seasonName(3, null)).toBe('Season 3');
    });

    it('captions a season 0 tile as Specials', () => {
        const caption = posterCaption({ type: 'Season', title: 'Season 0', tvShowTitle: 'Titus', seasonNumber: 0, seasonName: 'Season 0' });

        expect(caption.lines[0]).toBe('Specials');
    });
});
