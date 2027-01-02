import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { AxiosError, AxiosHeaders } from 'axios';
import { MemoryRouter } from 'react-router-dom';
import SearchBar from './SearchBar';
import type { AggregatedGlobalSearchResponse, TaggedBookSearchResult, TaggedLiveTvSearchResult } from '../../api/Discovery/searchService';
import type { DiscoveryItem } from '../../api/Discovery/discoveryService';

const mocks = vi.hoisted(() => ({
    searchAllServers: vi.fn(),
    discoverySearch: vi.fn(),
    discover: { value: true },
    play: vi.fn(),
    open: vi.fn(),
}));

vi.mock('../../api/Discovery/searchService', () => ({ searchService: { searchAllServers: mocks.searchAllServers } }));
vi.mock('../../api/Discovery/discoveryService', () => ({ discoveryService: { search: mocks.discoverySearch } }));
vi.mock('../../hooks/useFeatureFlags', () => ({ useFeatureFlags: () => ({ discover: mocks.discover.value }) }));
vi.mock('../../pages/Client/Audio/Music/storeMusicNav', () => ({ storeMusicNav: vi.fn() }));
vi.mock('../Search/useLiveTvSearchActions', () => ({
    useLiveTvSearchActions: () => ({ play: mocks.play, open: mocks.open, canRecord: () => true, isScheduled: () => false, modal: null }),
}));

const library = (...titles: string[]): AggregatedGlobalSearchResponse => ({
    query: 'blade',
    movies: [],
    tvShows: titles.map((title, index) => ({ id: `s${index}`, type: 'TvShow', title, serverId: 'home', serverName: 'Home' })),
    actors: [],
    collections: [],
    music: [],
    liveTv: [],
    books: [],
    audiobooks: [],
    comics: [],
    bookPeople: [],
    videoPeople: [],
    failedServerIds: [],
    serverCount: 1,
});

const book = (overrides: Partial<TaggedBookSearchResult>): TaggedBookSearchResult => ({
    id: 'b1', libraryId: 'l1', format: 'EBook', title: 'Salt Road', authors: 'Ada Salt', lengthSeconds: 7200, editions: 1, positionSeconds: 0, progress: 0, isFinished: false, addedAt: '2026-12-01T00:00:00Z', serverId: 's1', serverName: 'Home', ...overrides,
});

const PROGRAM = { id: 'prog1', channelId: 'sky.sports', title: 'Live Premier League', description: 'Arsenal v Chelsea', startTime: '2026-12-19T17:30:00Z', endTime: '2026-12-19T19:30:00Z', contentRating: 'NR' };

const liveResult = (overrides: Partial<TaggedLiveTvSearchResult> = {}): TaggedLiveTvSearchResult => ({
    channel: { id: 'ch1', playlistId: 'p1', playlistName: 'Sky', externalChannelId: 'sky.sports', channelNumber: '401', name: 'Sky Sports', streamUrl: 'vora-channel:ch1', kind: 'Tv', isHiddenByAdmin: false } as TaggedLiveTvSearchResult['channel'],
    program: PROGRAM,
    isLive: false,
    match: 'Program',
    recordingScheduled: false,
    serverId: 's1',
    serverName: 'Home',
    ...overrides,
});

const discoveryHit = (externalId: string, title: string): DiscoveryItem => ({ externalId, providerId: 'tmdb_discovery', title, type: 'Movie', year: 1982 });

const forbidden = () => new AxiosError('Request failed with status code 403', 'ERR_BAD_REQUEST', undefined, undefined,
    { status: 403, statusText: 'Forbidden', headers: {}, config: { headers: new AxiosHeaders() }, data: '' });

const type = (text: string) => fireEvent.change(screen.getByPlaceholderText('Search movies, shows, actors...'), { target: { value: text } });

const renderBar = () => render(<MemoryRouter><SearchBar /></MemoryRouter>);

const SETTLE = { timeout: 3000 };

describe('SearchBar', () => {
    beforeEach(() => {
        mocks.searchAllServers.mockReset();
        mocks.discoverySearch.mockReset();
        mocks.discover.value = true;
        mocks.play.mockReset();
        mocks.open.mockReset();
        vi.spyOn(console, 'error').mockImplementation(() => undefined);
    });

    it('names books and comics only when there are libraries of them', () => {
        const { rerender } = renderBar();
        expect(screen.getByPlaceholderText('Search movies, shows, actors...')).toBeInTheDocument();
        rerender(<MemoryRouter><SearchBar libraryTypes={['Movie', 'Audiobook', 'Comic']} /></MemoryRouter>);
        expect(screen.getByPlaceholderText('Search movies, shows, books, comics, actors...')).toBeInTheDocument();
    });

    it('lists what the library has, then what Discover has beyond it', async () => {
        mocks.searchAllServers.mockResolvedValue(library('Blade Runner 2099'));
        mocks.discoverySearch.mockResolvedValue([discoveryHit('1', 'Blade Runner 2099'), discoveryHit('78', 'Blade Runner')]);
        renderBar();

        type('Blade');

        expect(await screen.findByText('Blade Runner 2099', undefined, SETTLE)).toBeInTheDocument();
        expect(screen.getByText('Blade Runner')).toBeInTheDocument();
        expect(screen.getAllByText('Blade Runner 2099')).toHaveLength(1);
        expect(screen.getByText('Discovery')).toBeInTheDocument();
    });

    it('still shows the library results when Discover refuses the search', async () => {
        mocks.searchAllServers.mockResolvedValue(library('Blade Runner 2099'));
        mocks.discoverySearch.mockRejectedValue(forbidden());
        renderBar();

        type('Blade');

        expect(await screen.findByText('Blade Runner 2099', undefined, SETTLE)).toBeInTheDocument();
        expect(screen.queryByText('No results found.')).toBeNull();
        expect(screen.queryByText('Discovery')).toBeNull();
        expect(console.error).toHaveBeenCalledWith('Discovery search failed', expect.anything());
    });

    it('does not ask a server that has Discover off to search it', async () => {
        mocks.discover.value = false;
        mocks.searchAllServers.mockResolvedValue(library('Blade Runner 2099'));
        renderBar();

        type('Blade');

        expect(await screen.findByText('Blade Runner 2099', undefined, SETTLE)).toBeInTheDocument();
        expect(mocks.discoverySearch).not.toHaveBeenCalled();
    });

    it('says when nothing is found', async () => {
        mocks.searchAllServers.mockResolvedValue(library());
        mocks.discoverySearch.mockResolvedValue([]);
        renderBar();

        type('Blade');

        expect(await screen.findByText('No results found.', undefined, SETTLE)).toBeInTheDocument();
    });

    it('says when the library search itself fails, rather than that nothing was found', async () => {
        mocks.searchAllServers.mockRejectedValue(new Error('network down'));
        mocks.discoverySearch.mockResolvedValue([]);
        renderBar();

        type('Blade');

        expect(await screen.findByText("Couldn't search right now. Try again in a moment.", undefined, SETTLE)).toBeInTheDocument();
        expect(screen.queryByText('No results found.')).toBeNull();
    });

    it('closes the list, and forgets its results, when the text is cut back under three characters', async () => {
        mocks.searchAllServers.mockResolvedValue(library('Blade Runner 2099'));
        mocks.discoverySearch.mockResolvedValue([]);
        renderBar();
        type('Blade');
        await screen.findByText('Blade Runner 2099', undefined, SETTLE);

        type('Bl');

        expect(screen.queryByText('Blade Runner 2099')).toBeNull();
        expect(screen.queryByText(/Top results for/)).toBeNull();
    });

    it('does not search for fewer than three characters', async () => {
        renderBar();

        type('Bl');
        await new Promise(resolve => setTimeout(resolve, 600));

        expect(mocks.searchAllServers).not.toHaveBeenCalled();
        expect(mocks.discoverySearch).not.toHaveBeenCalled();
    });

    it('lists Live TV programmes and plays one that is on now', async () => {
        const onNow = liveResult({ isLive: true, program: { ...PROGRAM, id: 'prog0', title: 'Arsenal Live' } });
        mocks.searchAllServers.mockResolvedValue({ ...library(), liveTv: [onNow, liveResult()] });
        mocks.discoverySearch.mockResolvedValue([]);
        renderBar();

        type('arsenal');

        expect(await screen.findByText('Live Premier League', undefined, SETTLE)).toBeInTheDocument();
        expect(screen.getAllByText(/401 Sky Sports/)).toHaveLength(2);
        fireEvent.click(screen.getByText('Arsenal Live'));
        expect(mocks.play).toHaveBeenCalledWith(onNow);
        expect(mocks.open).not.toHaveBeenCalled();
    });

    it('opens a later programme to record it', async () => {
        const later = liveResult();
        mocks.searchAllServers.mockResolvedValue({ ...library(), liveTv: [later] });
        mocks.discoverySearch.mockResolvedValue([]);
        renderBar();

        type('arsenal');
        fireEvent.click(await screen.findByText('Live Premier League', undefined, SETTLE));

        expect(mocks.open).toHaveBeenCalledWith(later);
        expect(mocks.play).not.toHaveBeenCalled();
    });

    it('drops a slow answer to an earlier search instead of showing it over the newer one', async () => {
        let answerEarlier: (value: AggregatedGlobalSearchResponse) => void = () => undefined;
        mocks.searchAllServers
            .mockImplementationOnce(() => new Promise<AggregatedGlobalSearchResponse>(resolve => { answerEarlier = resolve; }))
            .mockResolvedValue(library('Blade Runner 2099'));
        mocks.discoverySearch.mockResolvedValue([]);
        renderBar();

        type('Bla');
        await waitFor(() => expect(mocks.searchAllServers).toHaveBeenCalledTimes(1), SETTLE);
        type('Blade');
        expect(await screen.findByText('Blade Runner 2099', undefined, SETTLE)).toBeInTheDocument();
        answerEarlier(library('Black Mirror'));
        await new Promise(resolve => setTimeout(resolve, 50));

        expect(screen.queryByText('Black Mirror')).toBeNull();
        expect(screen.getByText('Blade Runner 2099')).toBeInTheDocument();
    });
});

describe('SearchBar books', () => {
    it('lists books and audiobooks, then the people who made them', async () => {
        mocks.discoverySearch.mockResolvedValue([]);
        mocks.searchAllServers.mockResolvedValue({
            ...library(),
            books: [book({ id: 'e1', format: 'EBook', title: 'Salt Road' })],
            audiobooks: [book({ id: 'a1', format: 'Audiobook', title: 'Salt Road Home' })],
            comics: [{ id: 'c1', kind: 'Series', seriesId: 'c1', title: 'Salt Harbor', year: 2016, issues: 12, unread: 3, progress: 0, isFinished: false, serverId: 's1', serverName: 'Home' }],
            bookPeople: [{ id: 'p1', name: 'Ada Salt', roles: ['Author', 'Narrator'], libraryId: 'l1', libraryType: 'EBook', titles: 2, serverId: 'home', serverName: 'Home' }],
        });
        renderBar();

        type('salt');

        expect(await screen.findByText('Salt Road', undefined, SETTLE)).toBeInTheDocument();
        expect(screen.getByText('Book • Ada Salt')).toBeInTheDocument();
        expect(screen.getByText('Audiobook • Ada Salt')).toBeInTheDocument();
        expect(screen.getByText('Comic series')).toBeInTheDocument();
        expect(screen.getByText('Author, Narrator')).toBeInTheDocument();
        expect(screen.getByText('View more results')).toBeInTheDocument();
    });
});
