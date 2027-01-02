import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import SearchPage from './SearchPage';
import type { AggregatedGlobalSearchResponse, TaggedBookSearchResult, TaggedLiveTvSearchResult } from '../../api/Discovery/searchService';
import type { DiscoveryItem } from '../../api/Discovery/discoveryService';

const mocks = vi.hoisted(() => ({
    searchAllServers: vi.fn(),
    discoverySearch: vi.fn(),
    discover: { value: true },
    play: vi.fn(),
    open: vi.fn(),
    canRecord: { value: true },
    toggleReminder: vi.fn(),
    reminded: { value: new Set<string>() },
}));

vi.mock('../../api/Discovery/searchService', () => ({ searchService: { searchAllServers: mocks.searchAllServers } }));
vi.mock('../../api/Discovery/discoveryService', () => ({ discoveryService: { search: mocks.discoverySearch, getAdminConfigs: () => Promise.resolve([]) } }));
vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => ({ currentMedia: null, isPlaying: false, playMedia: vi.fn(), seek: vi.fn(), setMinimized: vi.fn(), togglePlayPause: vi.fn() }) }));
vi.mock('../../dialogs', () => ({ useDialog: () => ({ alert: vi.fn() }) }));
vi.mock('../../hooks/useFeatureFlags', () => ({ useFeatureFlags: () => ({ discover: mocks.discover.value }) }));
vi.mock('../../components/Search/useLiveTvSearchActions', () => ({
    useLiveTvSearchActions: () => ({
        play: mocks.play,
        open: mocks.open,
        canRecord: () => mocks.canRecord.value,
        isScheduled: (r: TaggedLiveTvSearchResult) => r.recordingScheduled,
        canRemind: (r: TaggedLiveTvSearchResult) => !r.isLive && !!r.program,
        hasReminder: (r: TaggedLiveTvSearchResult) => mocks.reminded.value.has(r.program?.id ?? ''),
        toggleReminder: mocks.toggleReminder,
        modal: null,
    }),
}));

const local = (titles: string[]): AggregatedGlobalSearchResponse => ({
    query: 'marvel',
    movies: titles.map((title, i) => ({ id: `m${i}`, title, serverId: 's1', serverName: 'Home' }) as unknown as AggregatedGlobalSearchResponse['movies'][number]),
    tvShows: [],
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

const hit = (externalId: string, title: string, inLibrary: boolean): DiscoveryItem => ({
    externalId,
    providerId: 'tmdb_discovery',
    title,
    type: 'Movie',
    year: 2019,
    inLibrary,
});

const renderSearch = () => render(
    <MemoryRouter initialEntries={['/search?q=marvel']}>
        <Routes>
            <Route path="/search" element={<SearchPage />} />
        </Routes>
    </MemoryRouter>,
);

describe('SearchPage discovery results', () => {
    beforeEach(() => {
        mocks.searchAllServers.mockReset();
        mocks.discoverySearch.mockReset();
        mocks.discover.value = true;
    });

    it('does not ask a server that has Discover off to search it, and still lists the library', async () => {
        mocks.discover.value = false;
        mocks.searchAllServers.mockResolvedValue(local(['Captain Marvel']));

        renderSearch();

        expect(await screen.findByText('Captain Marvel')).toBeInTheDocument();
        expect(mocks.discoverySearch).not.toHaveBeenCalled();
        expect(screen.queryByText('Discovery (not in library)')).toBeNull();
    });

    it('hides only what the server marks as in the library', async () => {
        mocks.searchAllServers.mockResolvedValue(local(['Captain Marvel']));
        mocks.discoverySearch.mockResolvedValue([
            hit('299537', 'Captain Marvel', true),
            hit('609681', 'The Marvels', true),
            hit('1003596', 'Marvel Studios: Assembled', false),
        ]);

        renderSearch();

        expect(await screen.findByText('Discovery (not in library)')).toBeInTheDocument();
        expect(screen.getByText('Marvel Studios: Assembled')).toBeInTheDocument();
        expect(screen.queryByText('The Marvels')).not.toBeInTheDocument();
        // Captain Marvel shows once: the library's copy, not a discovery hit.
        expect(screen.getAllByText('Captain Marvel')).toHaveLength(1);
    });

    it('keeps a title the library does not have even when a local title shares its name', async () => {
        mocks.searchAllServers.mockResolvedValue(local(['Heat']));
        mocks.discoverySearch.mockResolvedValue([hit('42', 'Heat', false)]);

        renderSearch();

        expect(await screen.findByText('Discovery (not in library)')).toBeInTheDocument();
        expect(screen.getAllByText('Heat')).toHaveLength(2);
    });
});

describe('SearchPage Live TV results', () => {
    beforeEach(() => {
        mocks.searchAllServers.mockReset();
        mocks.discoverySearch.mockReset();
        mocks.discoverySearch.mockResolvedValue([]);
        mocks.play.mockReset();
        mocks.open.mockReset();
        mocks.canRecord.value = true;
        mocks.toggleReminder.mockReset();
        mocks.reminded.value = new Set<string>();
    });

    it('shows each programme with its time and channel, Play when it is on and Record when it is later', async () => {
        const onNow = liveResult({ isLive: true, match: 'Channel', channel: { ...liveResult().channel, id: 'ch2', name: 'Live Football 03 : Arsenal vs Chelsea', channelNumber: '903' } });
        const later = liveResult();
        mocks.searchAllServers.mockResolvedValue({ ...local([]), liveTv: [onNow, later] });

        renderSearch();

        expect(await screen.findByText('Live TV')).toBeInTheDocument();
        expect(screen.getByText('Live Football 03 : Arsenal vs Chelsea')).toBeInTheDocument();
        expect(screen.getByText('Live now')).toBeInTheDocument();
        expect(screen.getByText('Live Premier League')).toBeInTheDocument();
        expect(screen.getByText('Arsenal v Chelsea')).toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: 'Play' }));
        expect(mocks.play).toHaveBeenCalledWith(onNow);

        fireEvent.click(screen.getByRole('button', { name: 'Record' }));
        expect(mocks.open).toHaveBeenCalledWith(later);
    });

    it('says Recording for a programme already set to record, and offers no Record without permission', async () => {
        mocks.canRecord.value = false;
        mocks.searchAllServers.mockResolvedValue({ ...local([]), liveTv: [liveResult({ recordingScheduled: true }), liveResult({ program: { ...PROGRAM, id: 'prog2', title: 'Match Replay' } })] });

        renderSearch();

        expect(await screen.findByText('Recording')).toBeInTheDocument();
        expect(screen.getByText('Match Replay')).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Record' })).toBeNull();
    });

    it('offers a reminder for a programme that is later, says when one is set, and none for one on now', async () => {
        const onNow = liveResult({ isLive: true, match: 'Channel', channel: { ...liveResult().channel, id: 'ch2', name: 'Sky Sports News' } });
        const later = liveResult();
        const alsoLater = liveResult({ program: { ...PROGRAM, id: 'prog2', title: 'Match Replay' } });
        mocks.reminded.value = new Set(['prog2']);
        mocks.searchAllServers.mockResolvedValue({ ...local([]), liveTv: [onNow, later, alsoLater] });

        renderSearch();

        fireEvent.click(await screen.findByRole('button', { name: 'Remind me' }));
        expect(mocks.toggleReminder).toHaveBeenCalledWith(later);
        expect(screen.getByRole('button', { name: 'Reminder set' })).toHaveAttribute('aria-pressed', 'true');
        expect(screen.getAllByRole('button', { name: /Remind me|Reminder set/ })).toHaveLength(2);
    });
});

describe('SearchPage book results', () => {
    beforeEach(() => {
        mocks.searchAllServers.mockReset();
        mocks.discoverySearch.mockReset();
        mocks.discoverySearch.mockResolvedValue([]);
    });

    it('gives books, audiobooks and their people sections of their own, people last', async () => {
        mocks.searchAllServers.mockResolvedValue({
            ...local(['Salt']),
            actors: [{ id: 'x1', name: 'Sal Actor', serverId: 's1', serverName: 'Home' }],
            books: [book({ id: 'e1', title: 'Salt Road', seriesName: 'Tideline', seriesPosition: 1 })],
            audiobooks: [book({ id: 'a1', title: 'Salt Road Home', format: 'Audiobook' })],
            comics: [{ id: 'c1', kind: 'Series', seriesId: 'c1', title: 'Salt Harbor', year: 2016, issues: 12, unread: 3, progress: 0, isFinished: false, serverId: 's1', serverName: 'Home' }],
            bookPeople: [{ id: 'p1', name: 'Ada Example', roles: ['Author'], libraryId: 'l1', libraryType: 'EBook', titles: 2, serverId: 's1', serverName: 'Home' }],
        });

        renderSearch();

        expect(await screen.findByText('Salt Road')).toBeInTheDocument();
        expect(screen.getByText('Tideline #1')).toBeInTheDocument();
        expect(screen.getByText('2 hr')).toBeInTheDocument();
        expect(screen.getByText('2016 · 12 issues')).toBeInTheDocument();
        const headings = screen.getAllByRole('heading').map(heading => heading.textContent);
        expect(headings.filter(text => ['Movies', 'Books', 'Audiobooks', 'Comics', 'People', 'Authors & Creators'].includes(text ?? ''))).toEqual(['Movies', 'Books', 'Audiobooks', 'Comics', 'People', 'Authors & Creators']);
    });
});
