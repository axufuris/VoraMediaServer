import { describe, it, expect } from 'vitest';
import type { SmartListAdminDto, SmartListRulesDto, SmartListSource } from '../../../api/Collections/smartListService';
import { describeLibraries, describeList, emptyForm, formFromList, requestFromForm, requestTurningOn, sortOptionsFor, toggleLibrary, withSource } from './smartListForm';

const list = (overrides: Partial<SmartListAdminDto> = {}): SmartListAdminDto => ({
    id: 'l1',
    title: 'Holiday Movies',
    source: 'Library',
    defaultKey: null,
    libraryIds: ['lib-1', 'lib-2'],
    filterRulesJson: JSON.stringify({ mediaTypes: ['Movie'], decade: 2000, genreIds: [10751], contentRating: 'PG', unwatchedOnly: true }),
    sortBy: 'ReleaseDateAsc',
    maxItems: 30,
    displayOrder: 4,
    showOnHomepage: true,
    showToFriends: false,
    activeStartMonth: 12,
    activeStartDay: 1,
    activeEndMonth: 1,
    activeEndDay: 6,
    collectionId: null,
    ...overrides,
});

describe('smart list form', () => {
    it('saves an edited list without losing the rules, library or season it had', () => {
        const saved = requestFromForm({ ...formFromList(list()), title: 'Holiday Films' }, 4);

        expect(saved).toMatchObject({
            title: 'Holiday Films',
            source: 'Library',
            libraryIds: ['lib-1', 'lib-2'],
            sortBy: 'ReleaseDateAsc',
            maxItems: 30,
            showToFriends: false,
            activeStartMonth: 12,
            activeStartDay: 1,
            activeEndMonth: 1,
            activeEndDay: 6,
        });
        expect(JSON.parse(saved.filterRulesJson)).toEqual({ mediaTypes: ['Movie'], decade: 2000, genreIds: [10751], contentRating: 'PG', unwatchedOnly: true });
    });

    it('turns a list off and on again without changing anything else about it', () => {
        const off = requestTurningOn(list(), false);
        expect(off).toEqual({ ...requestFromForm(formFromList(list()), 4), showOnHomepage: false });
        expect(off).toMatchObject({ title: 'Holiday Movies', displayOrder: 4, showToFriends: false, libraryIds: ['lib-1', 'lib-2'], activeStartMonth: 12 });

        const collectionList = list({ collectionId: 'c1', libraryIds: [], filterRulesJson: '{}', showOnHomepage: false });
        expect(requestTurningOn(collectionList, true)).toMatchObject({ collectionId: 'c1', showOnHomepage: true, displayOrder: 4 });
    });

    it('drops the season window when it is switched off', () => {
        const saved = requestFromForm({ ...formFromList(list()), seasonal: false }, 0);

        expect(saved.activeStartMonth).toBeNull();
        expect(saved.activeEndDay).toBeNull();
    });

    it('keeps a day that exists in the month', () => {
        const saved = requestFromForm({ ...emptyForm(), title: 'x', seasonal: true, startMonth: 2, startDay: 31, endMonth: 3, endDay: 1 }, 0);

        expect(saved.activeStartDay).toBe(29);
    });

    it('clamps the size to what the server accepts', () => {
        expect(requestFromForm({ ...emptyForm(), title: 'x', maxItems: 900 }, 0).maxItems).toBe(100);
        expect(requestFromForm({ ...emptyForm(), title: 'x', maxItems: 0 }, 0).maxItems).toBe(1);
    });

    it('a collection row sends the collection and no rules', () => {
        const saved = requestFromForm({ ...formFromList(list()), mode: 'collection', collectionId: 'c1' }, 0);

        expect(saved.collectionId).toBe('c1');
        expect(saved.libraryIds).toEqual([]);
        expect(saved.filterRulesJson).toBe('{}');
    });

    it('switching to a source that cannot use the sort picks its first one', () => {
        const form = withSource({ ...emptyForm(), sortBy: 'MostWatched', libraryIds: ['lib-1'] }, 'FavoriteChannels');

        expect(form.sortBy).toBe('TitleAsc');
        expect(form.libraryIds).toEqual([]);
    });

    it('offers Popular for movie and show rows and saves it', () => {
        expect(sortOptionsFor('Library').map(o => o.value)).toContain('Popular');
        expect(sortOptionsFor('RecentlyAddedMusic').map(o => o.value)).not.toContain('Popular');
        expect(sortOptionsFor('ContinueListening').map(o => o.value)).toEqual(['DateAddedDesc']);

        const saved = requestFromForm({ ...emptyForm(), title: 'Popular Movies & Shows', sortBy: 'Popular', mediaTypes: ['Movie', 'TvShow'] }, 2);

        expect(saved.sortBy).toBe('Popular');
        expect(JSON.parse(saved.filterRulesJson)).toEqual({ mediaTypes: ['Movie', 'TvShow'] });
    });

    it('switching from Popular to a source without it picks the first sort of the new source', () => {
        expect(withSource({ ...emptyForm(), sortBy: 'Popular' }, 'NewPodcastEpisodes').sortBy).toBe('DateAddedDesc');
    });

    it('podcast rows keep only their own options', () => {
        const form = { ...withSource({ ...emptyForm(), mediaTypes: ['Movie'], decade: '1990' }, 'NewPodcastEpisodes'), title: 'Pods', unwatchedOnly: true, days: '14' };

        expect(JSON.parse(requestFromForm(form, 0).filterRulesJson)).toEqual({ unwatchedOnly: true, days: 14 });
    });

    it('describes each kind of row', () => {
        const names = { collection: () => 'Christmas' };

        expect(describeList(list(), names.collection)).toBe('Movies · 2000s · 1 genre · Rated PG · Unwatched only · Dec 1 – Jan 6');
        expect(describeList(list({ source: 'NewPodcastEpisodes', libraryIds: [], activeStartMonth: null, filterRulesJson: '{"unwatchedOnly":true,"days":14}' }), names.collection))
            .toBe('New podcast episodes · Unplayed only · Last 14 days');
        expect(describeList(list({ collectionId: 'c1', libraryIds: [], activeStartMonth: null }), names.collection)).toBe('Collection: Christmas');
    });

    it('names the libraries each row reads from', () => {
        const names: Record<string, string> = { 'lib-1': 'Movies', 'lib-2': 'Family' };
        const libraryName = (id: string) => names[id];

        expect(describeLibraries(list(), libraryName)).toBe('Movies, Family');
        expect(describeLibraries(list({ libraryIds: [] }), libraryName)).toBe('All libraries');
        expect(describeLibraries(list({ source: 'RecentlyAddedMusic', libraryIds: [] }), libraryName)).toBe('All music libraries');
        expect(describeLibraries(list({ libraryIds: ['gone'] }), libraryName)).toBe('Removed library');
        expect(describeLibraries(list({ collectionId: 'c1' }), libraryName)).toBeNull();
        expect(describeLibraries(list({ source: 'FavoriteChannels', libraryIds: [] }), libraryName)).toBeNull();
    });

    it('picks libraries one at a time, and none picked means all of them', () => {
        const picked = toggleLibrary(toggleLibrary([], 'lib-1'), 'lib-2');

        expect(picked).toEqual(['lib-1', 'lib-2']);
        expect(toggleLibrary(picked, 'lib-1')).toEqual(['lib-2']);
        expect(toggleLibrary(['lib-2'], 'lib-2')).toEqual([]);
        expect(requestFromForm({ ...emptyForm(), title: 'x', libraryIds: picked }, 0).libraryIds).toEqual(['lib-1', 'lib-2']);
        expect(requestFromForm({ ...emptyForm(), title: 'x' }, 0).libraryIds).toEqual([]);
    });

    it('rows of books and comics keep the rules their source can use', () => {
        const form = { ...emptyForm(), title: 'x', libraryIds: ['books'], mediaTypes: ['Book', 'ComicIssue'], decade: '1990', unwatchedOnly: true, days: '90' };
        const rules = (source: SmartListSource) => JSON.parse(requestFromForm({ ...form, source }, 0).filterRulesJson) as SmartListRulesDto;

        expect(rules('Reading')).toEqual({ mediaTypes: ['Book', 'ComicIssue'], decade: 1990, unwatchedOnly: true });
        expect(rules('FavoriteReading')).toEqual({ mediaTypes: ['Book', 'ComicIssue'], unwatchedOnly: true });
        expect(rules('NextInSeries')).toEqual({ mediaTypes: ['Book', 'ComicIssue'] });
        expect(rules('NewFromFavorites')).toEqual({ mediaTypes: ['Book', 'ComicIssue'], days: 90 });
        expect(requestFromForm({ ...form, source: 'Reading' }, 0).libraryIds).toEqual(['books']);
        expect(requestFromForm({ ...form, source: 'ContinueReading' }, 0).libraryIds).toEqual([]);
    });

    it('describes a row of books and where it reads from', () => {
        const books = list({ source: 'Reading', libraryIds: [], activeStartMonth: null, filterRulesJson: '{"mediaTypes":["Book","Audiobook"],"decade":1990,"unwatchedOnly":true}' });

        expect(describeList(books, () => undefined)).toBe('Books, audiobooks & comics · E-books & Audiobooks · 1990s · Unread only');
        expect(describeLibraries(books, () => undefined)).toBe('All book and comic libraries');
    });

    it('moving between films and books drops the types the other one has', () => {
        const films = { ...emptyForm(), mediaTypes: ['Movie'] };
        const books = withSource(films, 'Reading');

        expect(books.mediaTypes).toEqual([]);
        expect(withSource({ ...books, mediaTypes: ['Book'] }, 'NewFromFavorites').mediaTypes).toEqual(['Book']);
        expect(withSource({ ...books, mediaTypes: ['Book'] }, 'Library').mediaTypes).toEqual([]);
    });

    it('a new source starts on all of its libraries', () => {
        expect(withSource({ ...emptyForm(), libraryIds: ['movies'] }, 'RecentlyAddedMusic').libraryIds).toEqual([]);
        expect(withSource({ ...emptyForm(), libraryIds: ['movies'] }, 'Library').libraryIds).toEqual(['movies']);
    });
});
