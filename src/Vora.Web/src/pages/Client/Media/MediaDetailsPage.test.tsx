import { afterEach, describe, it, expect, vi, beforeEach } from 'vitest';
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import MediaDetailsPage from './MediaDetailsPage';
import { PlayerContext, type PlayableMedia, type PlayerContextType } from '../../../contexts/usePlayer';
import type { Episode, MediaItem, RelatedRow, UpNextResultVM } from '../../../api/Media/mediaService';
import { StorageKeys } from '../../../utils/storageKeys';
import { ShowPageState, type MediaPageState } from '../../../utils/mediaPath';
import type { MediaMatchResult } from '../../../api/Media/libraryAdminService';
import type { AdminAlertEvent } from '../../../api/System/adminNotificationService';

const api = vi.hoisted(() => ({
    getMediaItem: vi.fn<(id: string) => Promise<MediaItem>>(),
    getUpNext: vi.fn<(id: string) => Promise<UpNextResultVM>>(),
    getRelated: vi.fn<(id: string) => Promise<RelatedRow[]>>(),
    markAsPlayed: vi.fn<(id: string, played: boolean) => Promise<void>>(),
    setRating: vi.fn<(id: string, rating: number | null) => Promise<void>>(),
    startSession: vi.fn<(mediaId: string, deviceId: string, start: number) => Promise<{ sessionId: string; streamUrl: string }>>(),
    alert: vi.fn<(message: string) => Promise<void>>(),
}));

vi.mock('../../../api/Media/mediaService', () => ({
    mediaService: {
        getMediaItem: (id: string) => api.getMediaItem(id),
        getUpNext: (id: string) => api.getUpNext(id),
        getRelated: (id: string) => api.getRelated(id),
        markAsPlayed: (id: string, played: boolean) => api.markAsPlayed(id, played),
        setRating: (id: string, rating: number | null) => api.setRating(id, rating),
    },
}));
const extraSession = vi.hoisted(() => ({ start: vi.fn<(extraId: string) => Promise<{ sessionId: string; streamUrl: string }>>() }));
vi.mock('../../../api/Streaming/streamingService', () => ({
    streamingService: {
        startSession: (mediaId: string, deviceId: string, start: number) => api.startSession(mediaId, deviceId, start),
        startExtraSession: (extraId: string) => extraSession.start(extraId),
    },
}));
const watchlist = vi.hoisted(() => ({
    check: vi.fn<(target: { mediaItemId: string }) => Promise<boolean>>(),
    toggle: vi.fn<(target: { mediaItemId: string }, details: { type: string; title: string }) => Promise<boolean>>(),
}));
vi.mock('../../../api/Watchlist/watchlistService', () => ({
    watchlistService: {
        check: (target: { mediaItemId: string }) => watchlist.check(target),
        toggle: (target: { mediaItemId: string }, details: { type: string; title: string }) => watchlist.toggle(target, details),
    },
}));
const prefs = vi.hoisted(() => ({ episodeLayout: 'Row' as 'Row' | 'List' }));
vi.mock('../../../api/Users/profileService', () => ({
    profileService: {
        getMyPlaybackPreferences: () => Promise.resolve({
            autoSkipIntro: false, autoSkipCredits: false, autoPlayNext: true, minimumCreditsSceneSeconds: 15, episodeLayout: prefs.episodeLayout,
        }),
    },
}));
const hub = vi.hoisted(() => ({
    adminAlert: null as ((alert: AdminAlertEvent) => void) | null,
    onMatched: null as ((result: MediaMatchResult) => void | Promise<void>) | null,
}));
vi.mock('../../../hooks/useSignalREvent', () => ({
    useSignalREvent: (name: string, handler: (alert: AdminAlertEvent) => void) => {
        if (name === 'AdminAlert') hub.adminAlert = handler;
    },
}));
vi.mock('../../../hooks/useTitleTrackChoices', () => ({
    useTitleTrackChoices: () => ({ videoId: '', audioId: '', subtitleId: 'none', audioPickedHere: false, pickReplaced: false }),
}));
vi.mock('../../../components/Media/TrackChoiceChips', () => ({ default: () => null }));
vi.mock('../../../components/Media/ItemMenu/useMediaItemActions', () => ({
    useMediaItemActions: (media: MediaItem | null, options: { onMatched?: (result: MediaMatchResult) => void | Promise<void> }) => {
        if (media && options.onMatched) hub.onMatched = options.onMatched;
        return {
            entries: media ? [
                { kind: 'action', key: `edit-${media.id}`, label: `Edit ${media.title}`, onSelect: () => undefined },
                { kind: 'submenu', key: 'manage', label: `Manage ${media.title}…`, entries: [{ kind: 'action', key: 'refresh', label: `Refresh ${media.title}`, onSelect: () => undefined }] },
            ] : [],
            dialogs: null,
        };
    },
}));
const backdrop = vi.hoisted(() => ({ autoPlay: true, last: null as { extraId?: string; active: boolean } | null, seen: [] as (string | undefined)[] }));
vi.mock('../../../hooks/useAutoPlayTrailers', () => ({ useAutoPlayTrailers: () => backdrop.autoPlay }));
const logos = vi.hoisted(() => ({ on: true }));
vi.mock('../../../hooks/useTitleLogos', () => ({ useTitleLogos: () => logos.on }));
vi.mock('../../../components/Client/Primitives/BackdropTrailer', () => ({
    useBackdropTrailer: (options: { extraId?: string; active: boolean }) => {
        backdrop.last = options;
        backdrop.seen.push(options.extraId);
        return { video: null, controls: null };
    },
}));
vi.mock('../../../dialogs', () => ({
    useDialog: () => ({ alert: (message: string) => api.alert(message), confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) }),
}));

const playMedia = vi.fn();
const scrollTo = vi.fn();

const player: PlayerContextType = {
    currentMedia: null, isPlaying: false, isMinimized: false, volume: 1, sessionId: null,
    playMedia, playQueue: vi.fn(), addToQueue: vi.fn(), playNext: vi.fn(), nextTrack: vi.fn(), previousTrack: vi.fn(), jumpToQueueIndex: vi.fn(),
    hasNext: false, hasPrevious: false, queue: [], queueIndex: 0, isShuffled: false, toggleShuffle: vi.fn(), repeatMode: 'off', cycleRepeatMode: vi.fn(),
    togglePlayPause: vi.fn(), seek: vi.fn(), skipForward: vi.fn(), skipBackward: vi.fn(), setMinimized: vi.fn(),
    isFullscreen: false, toggleFullscreen: vi.fn(), setFullscreen: vi.fn(), closePlayer: vi.fn(), setVolume: vi.fn(), changeStreams: vi.fn(),
    videoRef: { current: null }, radioSeed: null, radioLabel: null, startRadio: vi.fn(), getAudioAnalyser: () => null, playIfWanted: vi.fn(), holdPlayWish: vi.fn(),
};

const titles = ['Anjin', 'Servants of Two Masters', 'Tomorrow Is Tomorrow'];
const episode = (n: number, fields: Partial<Episode> = {}): Episode => ({ id: `ep-${n}`, episodeNumber: n, title: titles[n - 1], overview: `Plot of episode ${n}.`, durationMinutes: 60, ...fields });

const season = (number: number, fields: Partial<MediaItem> = {}): MediaItem => ({
    id: `season-${number}`, title: `Season ${number}`, type: 'Season', seasonNumber: number, overview: '',
    tvShowId: 'shogun', tvShowTitle: 'Shōgun', tvShowOverview: 'In Japan in the year 1600, at the dawn of a century-defining civil war.',
    libraryId: 'shows', collectionIds: [],
    cast: [{ actorId: 'sanada', tmdbId: 1, name: 'Hiroyuki Sanada', characterName: 'Yoshii Toranaga', order: 0, role: 'Actor' }],
    episodes: [episode(1, { isPlayed: true }), episode(2, { resumePositionSeconds: 1250 }), episode(3)],
    ...fields,
});

const servantsOfTwoMasters: MediaItem = {
    id: 'ep-2', title: 'Servants of Two Masters', type: 'Episode', seasonId: 'season-1', seasonNumber: 1, episodeNumber: 2, resumePositionSeconds: 1250,
    overview: 'Plot of episode 2.', tvShowTitle: 'Shōgun', libraryId: 'shows', collectionIds: [],
};

const tomorrowIsTomorrow: MediaItem = {
    id: 'ep-3', title: 'Tomorrow Is Tomorrow', type: 'Episode', seasonId: 'season-1', seasonNumber: 1, episodeNumber: 3,
    overview: 'Plot of episode 3.', tvShowTitle: 'Shōgun', libraryId: 'shows', collectionIds: [],
};

const show = (seasonCount: number): MediaItem => ({
    id: 'shogun', title: 'Shōgun', type: 'TvShow', overview: 'In Japan in the year 1600.', libraryId: 'shows', collectionIds: [],
    seasons: Array.from({ length: seasonCount }, (_, i) => ({ id: `season-${i + 1}`, seasonNumber: i + 1, title: `Season ${i + 1}`, episodeCount: 3 })),
    cast: season(1).cast,
});

let items: Record<string, MediaItem> = {};

const fromItems = (id: string) => {
    const item = items[id];
    return item ? Promise.resolve(item) : Promise.reject(new Error(`No ${id}`));
};

function deferred<T>() {
    let resolve: (value: T) => void = () => undefined;
    const promise = new Promise<T>(settle => { resolve = settle; });
    return { promise, resolve };
}

function Address() {
    const location = useLocation();
    return <output data-testid="address">{location.pathname + location.search}</output>;
}

function openPage(path: string, state?: MediaPageState) {
    const page = (isPlaying: boolean) => (
        <PlayerContext.Provider value={{ ...player, isPlaying }}>
            <MemoryRouter initialEntries={[state ? { pathname: path, state } : path]}>
                <Routes>
                    <Route path="/media/:id" element={<><MediaDetailsPage /><Address /></>} />
                </Routes>
            </MemoryRouter>
        </PlayerContext.Provider>
    );
    const view = render(page(false));
    return { ...view, setPlaying: (isPlaying: boolean) => view.rerender(page(isPlaying)) };
}

const loadsOf = (id: string) => api.getMediaItem.mock.calls.filter(([requested]) => requested === id).length;

const tile = (container: HTMLElement, episodeId: string) => {
    const found = container.querySelector<HTMLElement>(`[data-episode-id="${episodeId}"] [role="button"]`);
    if (!found) throw new Error(`No tile for ${episodeId}`);
    return found;
};

const heroOverview = () => screen.getByTestId('hero-overview');

// A season's tile in the show page's Seasons row, apart from its pill in the hero.
const seasonTile = (container: HTMLElement, name: string) => {
    const row = container.querySelector<HTMLElement>('[data-nav-row="Seasons"]');
    if (!row) throw new Error('No Seasons row');
    return within(row).getByText(name);
};

beforeEach(() => {
    vi.stubGlobal('matchMedia', (query: string) => ({ matches: false, media: query, addEventListener: vi.fn(), removeEventListener: vi.fn() }));
    vi.stubGlobal('scrollTo', scrollTo.mockReset());
    localStorage.clear();
    localStorage.setItem(StorageKeys.deviceId, 'device-1');
    prefs.episodeLayout = 'Row';
    backdrop.autoPlay = true;
    logos.on = true;
    backdrop.last = null;
    backdrop.seen = [];
    hub.adminAlert = null;
    hub.onMatched = null;
    playMedia.mockReset();
    items = { 'season-1': season(1), 'season-2': season(2, { episodes: [episode(1)] }), 'ep-2': servantsOfTwoMasters, 'ep-3': tomorrowIsTomorrow, shogun: show(2) };
    api.alert.mockReset().mockResolvedValue(undefined);
    watchlist.check.mockReset().mockResolvedValue(false);
    watchlist.toggle.mockReset().mockResolvedValue(true);
    api.markAsPlayed.mockReset().mockResolvedValue(undefined);
    api.setRating.mockReset().mockResolvedValue(undefined);
    api.startSession.mockReset().mockResolvedValue({ sessionId: 'session', streamUrl: '/play' });
    api.getUpNext.mockReset().mockImplementation(id => Promise.resolve(id === 'season-2'
        ? { nextItem: { id: 'ep-1', title: 'Anjin', type: 'Episode', seasonNumber: 2, episodeNumber: 1 }, relatedLists: [] }
        : { nextItem: { id: 'ep-2', title: 'Servants of Two Masters', type: 'Episode', seasonNumber: 1, episodeNumber: 2 }, relatedLists: [] }));
    api.getMediaItem.mockReset().mockImplementation(fromItems);
    api.getRelated.mockReset().mockResolvedValue([]);
});

describe('the related rows', () => {
    const similar: RelatedRow[] = [{ kind: 'Similar', title: 'Similar Shows', items: [{ id: 'rome', title: 'Rome', type: 'TvShow' }] }];

    it('draws the page without waiting for them, last of all', async () => {
        const related = deferred<RelatedRow[]>();
        api.getRelated.mockReturnValue(related.promise);
        const { container } = openPage('/media/shogun');
        await screen.findByText('Hiroyuki Sanada');

        await act(async () => { related.resolve(similar); await related.promise; });

        const rows = [...container.querySelectorAll('[data-nav-row]')].map(row => row.getAttribute('data-nav-row'));
        expect(rows.at(-1)).toBe('Similar Shows');
    });

    it("asks for the show's on a season page, once for all its seasons", async () => {
        openPage('/media/season-1');
        await screen.findByText('Hiroyuki Sanada');
        await waitFor(() => expect(api.getRelated).toHaveBeenCalledTimes(1));
        expect(api.getRelated).toHaveBeenCalledWith('shogun');
    });
});

describe('the trailer in place of the backdrop', () => {
    const dune: MediaItem = {
        id: 'dune', title: 'Dune', type: 'Movie', overview: 'A noble family becomes embroiled in a war.', libraryId: 'movies', collectionIds: [],
        extras: [
            { id: 'featurette', title: 'Making Dune', extraType: 'Featurette' },
            { id: 'dune-trailer', title: 'Trailer', extraType: 'Trailer' },
        ],
    };
    const other: PlayableMedia = { id: 'other', title: 'Something else', streamUrl: '/play/other' };

    const openDune = (currentMedia: PlayableMedia | null = null) => {
        items = { ...items, dune };
        const page = (playing: PlayableMedia | null) => (
            <PlayerContext.Provider value={{ ...player, currentMedia: playing, isPlaying: false }}>
                <MemoryRouter initialEntries={['/media/dune']}>
                    <Routes>
                        <Route path="/media/:id" element={<MediaDetailsPage />} />
                    </Routes>
                </MemoryRouter>
            </PlayerContext.Provider>
        );
        const view = render(page(currentMedia));
        return { setCurrentMedia: (playing: PlayableMedia | null) => view.rerender(page(playing)) };
    };

    it('hands the title its own trailer while nothing else is playing', async () => {
        openDune();
        await screen.findByRole('banner');

        expect(backdrop.last).toEqual(expect.objectContaining({ extraId: 'dune-trailer', active: true }));
    });

    it('shows the title logo, or the name on a device whose settings turn logos off', async () => {
        dune.logoUrl = '/api/artwork/dune-logo.png';
        openDune();
        expect(within(await screen.findByRole('heading', { level: 1 })).getByRole('img', { name: 'Dune' }).getAttribute('src')).toContain('dune-logo');
        cleanup();

        logos.on = false;
        openDune();
        await screen.findByRole('banner');
        const heading = screen.getByRole('heading', { level: 1, name: 'Dune' });
        expect(within(heading).queryByRole('img')).toBeNull();
        expect(heading).toHaveTextContent('Dune');
        dune.logoUrl = undefined;
    });

    it('keeps the backdrop image on a device whose settings turn trailers off', async () => {
        backdrop.autoPlay = false;
        openDune();
        await screen.findByRole('banner');

        expect(backdrop.last?.extraId).toBeUndefined();
    });

    it('holds the trailer while anything is in the player, paused or not', async () => {
        const { setCurrentMedia } = openDune(other);
        await screen.findByRole('banner');
        expect(backdrop.last?.active).toBe(false);

        setCurrentMedia(null);
        expect(backdrop.last?.active).toBe(true);
    });

    it('holds the trailer from the moment Play is pressed, before the player has the title', async () => {
        const started = deferred<{ sessionId: string; streamUrl: string }>();
        api.startSession.mockReturnValue(started.promise);
        openDune();
        fireEvent.click(await screen.findByRole('button', { name: /^Play(?! trailer)/ }));

        await waitFor(() => expect(backdrop.last?.active).toBe(false));

        await act(async () => { started.resolve({ sessionId: 'session', streamUrl: '/play' }); });
        expect(playMedia).toHaveBeenCalled();
    });
});

describe('the Play trailer button', () => {
    const linked = { videoKey: 'yt-key', name: 'Official Trailer', site: 'YouTube', type: 'Trailer', isOfficial: true };
    const movie = (fields: Partial<MediaItem>): MediaItem => ({
        id: 'dune', title: 'Dune', type: 'Movie', overview: 'A noble family becomes embroiled in a war.', libraryId: 'movies', collectionIds: [], ...fields,
    });

    const openMovie = async (fields: Partial<MediaItem>) => {
        items = { ...items, dune: movie(fields) };
        openPage('/media/dune');
        await screen.findByRole('banner');
    };

    beforeEach(() => {
        extraSession.start.mockReset().mockResolvedValue({ sessionId: 'extra-session', streamUrl: '/play/extra' });
    });

    it('plays the title\'s own trailer file before its linked trailer', async () => {
        await openMovie({
            extras: [{ id: 'featurette', title: 'Making Dune', extraType: 'Featurette' }, { id: 'dune-trailer', title: 'Teaser', extraType: 'Trailer' }],
            videos: [linked],
        });

        fireEvent.click(screen.getByRole('button', { name: 'Play trailer' }));

        await waitFor(() => expect(playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'dune-trailer', isExtra: true, streamUrl: '/play/extra' })));
        expect(extraSession.start).toHaveBeenCalledWith('dune-trailer');
        expect(screen.queryByTitle('Official Trailer')).not.toBeInTheDocument();
    });

    it('opens the linked trailer when the title has no trailer file', async () => {
        await openMovie({ extras: [{ id: 'featurette', title: 'Making Dune', extraType: 'Featurette' }], videos: [linked] });

        fireEvent.click(screen.getByRole('button', { name: 'Play trailer' }));

        expect(extraSession.start).not.toHaveBeenCalled();
        expect(playMedia).not.toHaveBeenCalled();
        expect(await screen.findByTitle('Official Trailer')).toBeInTheDocument();
    });

    it('is shown for a trailer file alone and hidden with no trailer at all', async () => {
        await openMovie({ extras: [{ id: 'dune-trailer', title: 'Teaser', extraType: 'Trailer' }], videos: [] });
        expect(screen.getByRole('button', { name: 'Play trailer' })).toBeInTheDocument();

        cleanup();
        await openMovie({ extras: [], videos: [] });
        expect(screen.queryByRole('button', { name: 'Play trailer' })).not.toBeInTheDocument();
    });
});

describe('a season page', () => {
    it('opens on the episode in progress, describes it, and resumes it from Play', async () => {
        const { container } = openPage('/media/season-1');

        const resume = await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });
        expect(within(screen.getByRole('banner')).getByText('Servants of Two Masters')).toBeInTheDocument();
        expect(heroOverview()).toHaveTextContent('Plot of episode 2.');
        expect(tile(container, 'ep-2')).toHaveAttribute('aria-current', 'true');

        fireEvent.click(resume);

        await waitFor(() => expect(api.startSession).toHaveBeenCalledWith('ep-2', 'device-1', 1250));
        expect(playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'ep-2', startPosition: 1250, playbackContextType: 'tvshow' }));
        expect(api.alert).not.toHaveBeenCalled();
    });

    it('describes the episode picked in the row, and plays that one from Play', async () => {
        const { container } = openPage('/media/season-1');
        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });

        fireEvent.click(tile(container, 'ep-3'));

        expect(await screen.findByRole('button', { name: 'Play S1 E3' })).toBeInTheDocument();
        expect(heroOverview()).toHaveTextContent('Plot of episode 3.');
        expect(tile(container, 'ep-3')).toHaveAttribute('aria-current', 'true');
        expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1?episode=ep-3');

        fireEvent.click(screen.getByRole('button', { name: 'Play S1 E3' }));
        await waitFor(() => expect(api.startSession).toHaveBeenCalledWith('ep-3', 'device-1', 0));
    });

    it('moves the selection along the row with the arrow keys', async () => {
        const { container } = openPage('/media/season-1');
        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });

        tile(container, 'ep-2').focus();
        fireEvent.keyDown(tile(container, 'ep-2'), { key: 'ArrowRight' });

        expect(tile(container, 'ep-3')).toHaveFocus();
        expect(await screen.findByRole('button', { name: 'Play S1 E3' })).toBeInTheDocument();
    });

    it("plays an episode straight from the round button on its picture", async () => {
        openPage('/media/season-1');

        fireEvent.click(await screen.findByRole('button', { name: 'Play Tomorrow Is Tomorrow' }));

        await waitFor(() => expect(api.startSession).toHaveBeenCalledWith('ep-3', 'device-1', 0));
        expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1');
    });

    it('marks and rates the selected episode, and keeps the season for the menu', async () => {
        openPage('/media/season-1');
        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });

        fireEvent.click(screen.getByRole('button', { name: 'Mark as watched' }));
        await waitFor(() => expect(api.markAsPlayed).toHaveBeenCalledWith('ep-2', true));

        fireEvent.click(screen.getByRole('button', { name: 'More actions' }));
        const menu = screen.getByRole('menu');
        expect(within(menu).getByText('S1 E2 · Servants of Two Masters')).toBeInTheDocument();
        expect(within(menu).getByRole('menuitem', { name: 'Edit Servants of Two Masters' })).toBeInTheDocument();
        expect(within(menu).getByRole('menuitem', { name: 'Edit Season 1' })).toBeInTheDocument();
        expect(within(menu).getByRole('menuitem', { name: 'Rate Season 1' })).toBeInTheDocument();
        fireEvent.click(within(menu).getByRole('menuitem', { name: 'Mark Season 1 as watched' }));
        await waitFor(() => expect(api.markAsPlayed).toHaveBeenCalledWith('season-1', true));
    });

    it("falls back to the show's overview when neither the episode nor the season has one", async () => {
        items['ep-2'] = { ...servantsOfTwoMasters, overview: '' };
        items['season-1'] = season(1, { episodes: [episode(1, { isPlayed: true }), episode(2, { resumePositionSeconds: 1250, overview: '' }), episode(3)] });
        openPage('/media/season-1');

        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });
        expect(heroOverview()).toHaveTextContent('In Japan in the year 1600, at the dawn of a century-defining civil war.');
    });

    it("shows the selected episode's cast, and the season's while an episode has none of its own", async () => {
        items['ep-2'] = { ...servantsOfTwoMasters, cast: [{ actorId: 'sawai', tmdbId: 2, name: 'Anna Sawai', characterName: 'Toda Mariko', order: 0, role: 'Actor' }] };
        const { container } = openPage('/media/season-1');

        expect(await screen.findByText('Anna Sawai')).toBeInTheDocument();
        expect(screen.queryByText('Hiroyuki Sanada')).toBeNull();

        fireEvent.click(tile(container, 'ep-3'));

        expect(await screen.findByText('Hiroyuki Sanada')).toBeInTheDocument();
        await waitFor(() => expect(screen.queryByText('Anna Sawai')).toBeNull());
    });

    it('lists the episodes above the cast', async () => {
        openPage('/media/season-1');

        const episodes = await screen.findByText('Episodes');
        const cast = screen.getByText('Cast & Crew');

        expect(episodes.compareDocumentPosition(cast) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    });

    it("switches to another season from the pills at the top", async () => {
        openPage('/media/season-1');

        const pills = await screen.findByRole('navigation', { name: 'Seasons' });
        expect(within(pills).getByRole('button', { name: 'Season 1' })).toHaveAttribute('aria-current', 'page');
        fireEvent.click(within(pills).getByRole('button', { name: 'Season 2' }));

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-2'));
        expect(await screen.findByRole('button', { name: 'Play S2 E1' })).toBeInTheDocument();
    });

    // Drawn as each part came in, the hero's lines moved: the season's own
    // name first, then its episode's title and number a moment later.
    it('keeps the season it was on until the picked one has its episode, with the picked pill lit at once', async () => {
        openPage('/media/season-1');
        await screen.findByRole('navigation', { name: 'Seasons' });
        const upNext = deferred<UpNextResultVM>();
        api.getUpNext.mockImplementation(() => upNext.promise);

        fireEvent.click(within(screen.getByRole('navigation', { name: 'Seasons' })).getByRole('button', { name: 'Season 2' }));

        await waitFor(() => expect(api.getUpNext).toHaveBeenCalledWith('season-2'));
        const hero = screen.getByRole('banner');
        expect(within(hero).getByRole('button', { name: 'Season 2' })).toHaveAttribute('aria-current', 'page');
        expect(within(hero).getByText('Servants of Two Masters')).toBeInTheDocument();
        expect(within(hero).getByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();

        upNext.resolve({ nextItem: { id: 'ep-1', title: 'Anjin', type: 'Episode', seasonNumber: 2, episodeNumber: 1 }, relatedLists: [] });

        expect(await within(hero).findByRole('button', { name: 'Play S2 E1' })).toBeInTheDocument();
        expect(within(hero).getByText('Anjin')).toBeInTheDocument();
    });

    it('loads once when it opens, and again when the player closes', async () => {
        const { setPlaying } = openPage('/media/season-1');
        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });

        await act(() => new Promise(settle => setTimeout(settle, 700)));
        expect(loadsOf('season-1')).toBe(1);

        setPlaying(true);
        setPlaying(false);

        await waitFor(() => expect(loadsOf('season-1')).toBe(2), { timeout: 1500 });
        expect(screen.getByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
    });

    it('draws a season page with its pills and its episode at once', async () => {
        const show = deferred<MediaItem>();
        api.getMediaItem.mockImplementation(id => id === 'shogun' ? show.promise : fromItems(id));
        openPage('/media/season-1');

        await waitFor(() => expect(api.getMediaItem).toHaveBeenCalledWith('shogun'));
        expect(screen.queryByRole('banner')).toBeNull();

        show.resolve(items.shogun);

        const hero = await screen.findByRole('banner');
        expect(within(hero).getByRole('navigation', { name: 'Seasons' })).toBeInTheDocument();
        expect(within(hero).getByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
    });

    // The title menu no longer offers "Go to show": the Show pill, first in
    // the row, is the way there.
    it('opens the show from the Show pill before the seasons', async () => {
        openPage('/media/season-1');

        const pills = await screen.findByRole('navigation', { name: 'Seasons' });
        const names = within(pills).getAllByRole('button').map(pill => pill.textContent);
        expect(names).toEqual(['Show', 'Season 1', 'Season 2']);
        fireEvent.click(within(pills).getByRole('button', { name: 'Show: Shōgun' }));

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/shogun'));
    });

    // Both halves of the menu come from the same actions, so both have a
    // "manage" row; each must open its own title's rows.
    it("opens the season's own Manage rows, not the episode's", async () => {
        openPage('/media/season-1');

        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });
        fireEvent.click(screen.getByRole('button', { name: 'More actions' }));
        const menu = screen.getByRole('menu');
        fireEvent.click(within(menu).getByRole('menuitem', { name: 'Manage Season 1…' }));

        expect(within(menu).getByRole('menuitem', { name: 'Refresh Season 1' })).toBeInTheDocument();
        expect(within(menu).queryByRole('menuitem', { name: 'Refresh Servants of Two Masters' })).toBeNull();
        expect(within(menu).getByRole('menuitem', { name: 'Back' })).toBeInTheDocument();
    });
});

describe('an episode link', () => {
    it('opens its season with the episode selected', async () => {
        const { container } = openPage('/media/ep-3');

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1?episode=ep-3'));
        expect(await screen.findByRole('button', { name: 'Play S1 E3' })).toBeInTheDocument();
        expect(tile(container, 'ep-3')).toHaveAttribute('aria-current', 'true');
        expect(heroOverview()).toHaveTextContent('Plot of episode 3.');
    });
});

describe('a one-season show', () => {
    beforeEach(() => { items.shogun = show(1); });

    it('opens on its season, wherever it is opened from', async () => {
        const { container } = openPage('/media/shogun');

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1'));
        expect(await screen.findByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
        expect(tile(container, 'ep-2')).toHaveAttribute('aria-current', 'true');
        expect(screen.queryByText('Seasons')).toBeNull();
    });

    it("opens the show's own page from the Show pill, with its season in a Seasons row", async () => {
        const { container } = openPage('/media/shogun');

        const pills = await screen.findByRole('navigation', { name: 'Seasons' });
        expect(within(pills).getAllByRole('button').map(pill => pill.textContent)).toEqual(['Show', 'Season 1']);
        fireEvent.click(within(pills).getByRole('button', { name: 'Show: Shōgun' }));

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/shogun'));
        expect(await screen.findByText('Seasons')).toBeInTheDocument();
        expect(screen.queryByText('Episodes')).toBeNull();
        expect(await screen.findByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
        expect(within(screen.getByRole('navigation', { name: 'Seasons' })).getByRole('button', { name: 'Show: Shōgun' })).toHaveAttribute('aria-current', 'page');

        fireEvent.click(seasonTile(container, 'Season 1'));

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1'));
    });
});

describe("a library's TV settings", () => {
    const across = (id: string, seasonNumber: number, episodeNumber: number, fields: Partial<Episode> = {}): Episode =>
        ({ ...episode(episodeNumber), id, seasonId: `season-${seasonNumber}`, seasonNumber, ...fields });
    const chips = (container: HTMLElement) => Array.from(container.querySelectorAll<HTMLElement>('[data-episode-id]')).map(tileOf => tileOf.dataset.episodeId);

    const hideSeasons = () => {
        const hidden = { seasonsHidden: true, episodesOnShow: true };
        items.shogun = {
            ...show(2), ...hidden,
            episodes: [across('ep-1', 1, 1), across('ep-2', 1, 2, { resumePositionSeconds: 1250 }), across('s2-1', 2, 1), across('sp-1', 0, 1)],
        };
        items['season-2'] = season(2, { ...hidden, episodes: [across('s2-1', 2, 1)] });
        items['ep-3'] = { ...tomorrowIsTomorrow, ...hidden, tvShowId: 'shogun' };
    };

    it('lists every episode on the show, with no season pills or Seasons row, where seasons are hidden', async () => {
        hideSeasons();
        const { container } = openPage('/media/shogun');

        expect(await screen.findByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
        expect(chips(container)).toEqual(['ep-1', 'ep-2', 's2-1', 'sp-1']);
        expect(screen.getByText('S2 E1')).toBeInTheDocument();
        expect(screen.getByText('Specials E1')).toBeInTheDocument();
        expect(screen.queryByText('Seasons')).toBeNull();
        expect(screen.queryByRole('navigation', { name: 'Seasons' })).toBeNull();

        fireEvent.click(tile(container, 's2-1'));

        expect(await screen.findByRole('button', { name: 'Play S2 E1' })).toBeInTheDocument();
    });

    it('opens a season on its show, at that season\'s first episode, where seasons are hidden', async () => {
        hideSeasons();
        openPage('/media/season-2');

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/shogun?episode=s2-1'));
        expect(await screen.findByRole('button', { name: 'Play S2 E1' })).toBeInTheDocument();
    });

    it('opens an episode on its show, and keeps the one a season\'s address asks for', async () => {
        hideSeasons();
        const { unmount } = openPage('/media/ep-3');
        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/shogun?episode=ep-3'));
        unmount();

        openPage('/media/season-2?episode=sp-1');
        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/shogun?episode=sp-1'));
    });

    it('leaves the pills off a one-season show whose seasons are hidden', async () => {
        items.shogun = { ...show(1), seasonsHidden: true };
        items['season-1'] = season(1, { seasonsHidden: true });
        openPage('/media/shogun', ShowPageState);

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1'));
        expect(await screen.findByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
        expect(screen.queryByRole('navigation', { name: 'Seasons' })).toBeNull();
    });

    it('lists the newest episode first and still plays the next one to watch', async () => {
        items['season-1'] = season(1, { newestEpisodesFirst: true });
        const { container } = openPage('/media/season-1');

        expect(await screen.findByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
        expect(chips(container)).toEqual(['ep-3', 'ep-2', 'ep-1']);
    });

    it('names the season as the server does', async () => {
        items['season-1'] = season(1, { title: 'Book One: Water', seasonName: 'Season 1' });
        openPage('/media/season-1');

        fireEvent.click(await screen.findByRole('button', { name: 'More actions' }));

        expect(screen.getByText('Rate Season 1')).toBeInTheDocument();
    });

    it('loads the page once, whichever episode is picked', async () => {
        hideSeasons();
        const { container } = openPage('/media/shogun');
        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });

        fireEvent.click(tile(container, 's2-1'));
        await screen.findByRole('button', { name: 'Play S2 E1' });

        expect(loadsOf('shogun')).toBe(1);
    });
});

describe('a show page', () => {
    it("shows a one-season show's season in its Seasons row, as for any show", async () => {
        items.shogun = show(1);
        const { container } = openPage('/media/shogun', ShowPageState);

        expect(await screen.findByText('Seasons')).toBeInTheDocument();
        expect(screen.queryByText('Episodes')).toBeNull();
        expect(await screen.findByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
        expect(api.getMediaItem).not.toHaveBeenCalledWith('season-1');

        fireEvent.click(seasonTile(container, 'Season 1'));

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1'));
    });

    // The pills a season page has, with the show's own pill lit: a season is
    // one click away, and Back comes back to the show.
    it('has the season pills at the top, with the Show pill lit first', async () => {
        openPage('/media/shogun');

        const pills = await screen.findByRole('navigation', { name: 'Seasons' });
        expect(within(screen.getByRole('banner')).getByRole('navigation', { name: 'Seasons' })).toBe(pills);
        expect(within(pills).getAllByRole('button').map(pill => pill.textContent)).toEqual(['Show', 'Season 1', 'Season 2']);
        const showPill = within(pills).getByRole('button', { name: 'Show: Shōgun' });
        expect(showPill).toHaveAttribute('aria-current', 'page');
        expect(within(pills).getByRole('button', { name: 'Season 1' })).not.toHaveAttribute('aria-current');

        fireEvent.click(showPill);
        expect(screen.getByTestId('address')).toHaveTextContent('/media/shogun');

        fireEvent.click(within(pills).getByRole('button', { name: 'Season 2' }));

        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-2'));
        expect(await screen.findByRole('button', { name: 'Play S2 E1' })).toBeInTheDocument();
    });

    it('keeps the Seasons row for a show with more than one season', async () => {
        openPage('/media/shogun');

        expect(await screen.findByText('Seasons')).toBeInTheDocument();
        expect(screen.queryByText('Episodes')).toBeNull();
    });

    it("is drawn once its next episode is in, so Play doesn't change under it", async () => {
        const upNext = deferred<UpNextResultVM>();
        api.getUpNext.mockImplementation(() => upNext.promise);
        openPage('/media/shogun');

        await waitFor(() => expect(api.getUpNext).toHaveBeenCalledWith('shogun'));
        expect(screen.queryByRole('banner')).toBeNull();

        upNext.resolve({ nextItem: { id: 'ep-2', title: 'Servants of Two Masters', type: 'Episode', seasonNumber: 1, episodeNumber: 2 }, relatedLists: [] });

        const hero = await screen.findByRole('banner');
        expect(within(hero).getByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
    });
});

describe("a season page's trailer and extras", () => {
    const showTrailer = { id: 'show-trailer', title: 'Shōgun Trailer', extraType: 'Trailer', thumbnailUrl: '/api/artwork/extra/show-trailer', fromShow: true };
    const seasonTrailer = { id: 'season-trailer', title: 'Season 2 Trailer', extraType: 'Trailer', thumbnailUrl: '/api/artwork/extra/season-trailer' };
    const showTeaser = { videoKey: 'show-teaser', name: 'Show Teaser', site: 'YouTube', type: 'Trailer', isOfficial: true, fromShow: true };
    const seasonTeaser = { videoKey: 'season-teaser', name: 'Season Teaser', site: 'YouTube', type: 'Trailer', isOfficial: true };

    beforeEach(() => {
        extraSession.start.mockReset().mockResolvedValue({ sessionId: 'extra-session', streamUrl: '/play/extra' });
    });

    it('plays the trailer file the server picked, behind the hero and from Play trailer', async () => {
        items['season-2'] = season(2, {
            episodes: [episode(1)],
            extras: [seasonTrailer, showTrailer],
            trailerPick: { backdropExtraId: 'show-trailer', button: [{ extraId: 'show-trailer' }, { extraId: 'season-trailer' }] },
        });
        openPage('/media/season-2');

        expect(await screen.findByText('Extras')).toBeInTheDocument();
        await waitFor(() => expect(backdrop.last?.extraId).toBe('show-trailer'));

        fireEvent.click(screen.getByRole('button', { name: 'Play trailer' }));

        await waitFor(() => expect(extraSession.start).toHaveBeenCalledWith('show-trailer'));
    });

    it("keeps the image when the server picks no backdrop trailer, and plays the button's first option it has", async () => {
        items['season-2'] = season(2, {
            episodes: [episode(1)],
            extras: [seasonTrailer],
            videos: [seasonTeaser, showTeaser],
            trailerPick: { backdropExtraId: null, button: [{ extraId: 'gone' }, { videoKey: 'show-teaser' }, { extraId: 'season-trailer' }] },
        });
        openPage('/media/season-2');

        expect(await screen.findByText('Extras')).toBeInTheDocument();
        expect(backdrop.seen.every(extraId => extraId === undefined)).toBe(true);

        fireEvent.click(screen.getByRole('button', { name: 'Play trailer' }));

        expect(document.querySelector('iframe')?.getAttribute('src')).toContain('youtube.com/embed/show-teaser');
        expect(extraSession.start).not.toHaveBeenCalled();
    });

    it("captions the show's extras on a season page and lists them after the season's own", async () => {
        items['season-2'] = season(2, {
            episodes: [episode(1)],
            extras: [seasonTrailer, showTrailer],
            videos: [seasonTeaser, showTeaser],
            trailerPick: { backdropExtraId: 'season-trailer', button: [{ extraId: 'season-trailer' }] },
        });
        const { container } = openPage('/media/season-2');

        expect(await screen.findByText('Extras')).toBeInTheDocument();
        const row = container.querySelector<HTMLElement>('[data-nav-row="Extras"]') ?? container;
        expect([...row.querySelectorAll('img[alt]')].map(image => image.getAttribute('alt'))).toEqual(['Season 2 Trailer', 'Season Teaser', 'Shōgun Trailer', 'Show Teaser']);
        expect(within(row).getAllByText('From the show')).toHaveLength(2);
    });

    it("plays an older server's own first trailer file, which sends no pick", async () => {
        items['season-2'] = season(2, { episodes: [episode(1)], extras: [seasonTrailer], videos: [seasonTeaser] });
        openPage('/media/season-2');

        await waitFor(() => expect(backdrop.last?.extraId).toBe('season-trailer'));
        fireEvent.click(await screen.findByRole('button', { name: 'Play trailer' }));

        await waitFor(() => expect(extraSession.start).toHaveBeenCalledWith('season-trailer'));
    });

    it('keeps the same trailer going from the show page to its seasons and back', async () => {
        const pick = { backdropExtraId: 'show-trailer', button: [{ extraId: 'show-trailer' }] };
        items.shogun = { ...show(2), extras: [{ ...showTrailer, fromShow: false }], trailerPick: pick };
        items['season-1'] = season(1, { extras: [showTrailer], trailerPick: pick });
        items['season-2'] = season(2, { episodes: [episode(1)], extras: [showTrailer], trailerPick: pick });
        const { container } = openPage('/media/shogun');

        expect(await screen.findByText('Seasons')).toBeInTheDocument();
        await waitFor(() => expect(backdrop.last?.extraId).toBe('show-trailer'));
        const firstShown = backdrop.seen.indexOf('show-trailer');

        fireEvent.click(seasonTile(container, 'Season 2'));
        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/season-2'));
        const pills = await screen.findByRole('navigation', { name: 'Seasons' });
        fireEvent.click(within(pills).getByRole('button', { name: 'Season 1' }));
        await waitFor(() => expect(screen.getByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument());
        fireEvent.click(within(screen.getByRole('navigation', { name: 'Seasons' })).getByRole('button', { name: 'Show: Shōgun' }));
        await waitFor(() => expect(screen.getByTestId('address')).toHaveTextContent('/media/shogun'));
        expect(await screen.findByText('Seasons')).toBeInTheDocument();

        expect(backdrop.seen.slice(firstShown).every(extraId => extraId === 'show-trailer')).toBe(true);
    });

    it('has no trailer on a season page when neither the season nor its show has one', async () => {
        openPage('/media/season-1');

        expect(await screen.findByRole('button', { name: 'Resume S1 E2 20:50' })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Play trailer' })).toBeNull();
        expect(screen.queryByText('Extras')).toBeNull();
        expect(backdrop.seen.every(extraId => extraId === undefined)).toBe(true);
    });
});

describe("a show's next episode", () => {
    beforeEach(() => { vi.useFakeTimers({ toFake: ['Date'] }); vi.setSystemTime(new Date('2026-10-25T12:00:00')); });
    afterEach(() => { vi.useRealTimers(); });

    const upcoming = (airDate: string) => JSON.stringify([{ SeasonNumber: 3, EpisodeNumber: 1, Title: 'Crimson Sky', AirDate: airDate }]);

    it('says when the next one airs', async () => {
        items.shogun = { ...show(2), upcomingEpisodesJson: upcoming('2026-11-04') };
        openPage('/media/shogun');

        expect(await screen.findByText(/Season 3 · Episode 1 — Crimson Sky/)).toBeInTheDocument();
        expect(screen.getByText(/^Airs /)).toBeInTheDocument();
    });

    it('says one that airs today still airs', async () => {
        items.shogun = { ...show(2), upcomingEpisodesJson: upcoming('2026-10-25') };
        openPage('/media/shogun');

        expect(await screen.findByText(/Season 3 · Episode 1 — Crimson Sky/)).toBeInTheDocument();
        expect(screen.getByText(/^Airs /)).toBeInTheDocument();
    });

    // The server leaves out every episode the library holds, so one that has
    // aired is still to come here: it aired, it isn't in the library yet.
    it('says one that has already aired aired', async () => {
        items.shogun = { ...show(2), upcomingEpisodesJson: upcoming('2026-10-21') };
        openPage('/media/shogun');

        expect(await screen.findByText(/Season 3 · Episode 1 — Crimson Sky/)).toBeInTheDocument();
        expect(screen.getByText(/^Aired /)).toBeInTheDocument();
    });

    it('shows nothing once the library holds every episode it knew of', async () => {
        items.shogun = { ...show(2), upcomingEpisodesJson: '[]' };
        openPage('/media/shogun');

        expect(await screen.findByText('Seasons')).toBeInTheDocument();
        expect(screen.queryByText(/Next/)).toBeNull();
    });
});

describe('a profile that shows episodes as a list', () => {
    beforeEach(() => { prefs.episodeLayout = 'List'; });

    const listed = (container: HTMLElement, episodeId: string) => {
        const found = container.querySelector<HTMLElement>(`[data-episode-id="${episodeId}"]`);
        if (!found) throw new Error(`No listed ${episodeId}`);
        return found;
    };

    it('lists every episode with its plot instead of the row, and highlights the one the page describes', async () => {
        const { container } = openPage('/media/season-1');

        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });
        expect(await screen.findByText('Plot of episode 1.')).toBeInTheDocument();
        expect(screen.getByText('Plot of episode 3.')).toBeInTheDocument();
        expect(listed(container, 'ep-2')).toHaveAttribute('aria-current', 'true');
        expect(listed(container, 'ep-3')).not.toHaveAttribute('aria-current');
        expect(container.querySelector('[data-episode-id] [role="button"]')).toBeNull();
    });

    it('describes an episode picked by its title, and scrolls up to show it', async () => {
        const { container } = openPage('/media/season-1');
        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });

        fireEvent.click(await screen.findByRole('button', { name: '3. Tomorrow Is Tomorrow' }));

        expect(await screen.findByRole('button', { name: 'Play S1 E3' })).toBeInTheDocument();
        expect(heroOverview()).toHaveTextContent('Plot of episode 3.');
        expect(listed(container, 'ep-3')).toHaveAttribute('aria-current', 'true');
        expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1?episode=ep-3');
        expect(scrollTo).toHaveBeenCalledWith({ top: 0, behavior: 'smooth' });
    });

    it('plays an episode from its picture, from where it was left', async () => {
        openPage('/media/season-1');

        fireEvent.click(await screen.findByRole('button', { name: 'Resume Servants of Two Masters' }));

        await waitFor(() => expect(api.startSession).toHaveBeenCalledWith('ep-2', 'device-1', 1250));
        expect(screen.getByTestId('address')).toHaveTextContent('/media/season-1');
    });

    it("lists no episodes on a one-season show's page, only its Seasons row", async () => {
        items.shogun = show(1);
        openPage('/media/shogun', ShowPageState);

        expect(await screen.findByText('Seasons')).toBeInTheDocument();
        await screen.findByRole('button', { name: 'Resume S1 E2 20:50' });
        expect(screen.queryByRole('button', { name: '3. Tomorrow Is Tomorrow' })).toBeNull();
    });
});

describe('the watchlist button on a show, a season and an episode', () => {
    it.each([
        ['a show page', '/media/shogun', 'shogun'],
        ['a season page', '/media/season-1', 'season-1'],
        ["an episode's link, which opens its season", '/media/ep-2', 'season-1'],
    ])('reads as on for %s when the server says its show is on the watchlist', async (_name, path, askedAbout) => {
        watchlist.check.mockResolvedValue(true);
        openPage(path);

        const button = await screen.findByRole('button', { name: 'Remove from watchlist' });

        expect(button).toHaveAttribute('aria-pressed', 'true');
        expect(watchlist.check).toHaveBeenCalledWith({ mediaItemId: askedAbout });
    });

    it.each([
        ['a show page', '/media/shogun', 'shogun', 'TvShow'],
        ['a season page', '/media/season-1', 'season-1', 'Season'],
        ["an episode's link, which opens its season", '/media/ep-2', 'season-1', 'Season'],
    ])('adds with the page\'s own id from %s, and the button follows what the server answers', async (_name, path, sent, type) => {
        watchlist.check.mockResolvedValue(false);
        watchlist.toggle.mockResolvedValue(true);
        openPage(path);

        fireEvent.click(await screen.findByRole('button', { name: 'Add to watchlist' }));

        expect(await screen.findByRole('button', { name: 'Remove from watchlist' })).toHaveAttribute('aria-pressed', 'true');
        expect(watchlist.toggle).toHaveBeenCalledWith({ mediaItemId: sent }, expect.objectContaining({ type }));
    });

    it('takes it off from a season page when the show is on the list, and the button follows', async () => {
        watchlist.check.mockResolvedValue(true);
        watchlist.toggle.mockResolvedValue(false);
        openPage('/media/season-1');

        fireEvent.click(await screen.findByRole('button', { name: 'Remove from watchlist' }));

        expect(await screen.findByRole('button', { name: 'Add to watchlist' })).toHaveAttribute('aria-pressed', 'false');
        expect(watchlist.toggle).toHaveBeenCalledWith({ mediaItemId: 'season-1' }, expect.anything());
    });

    it('asks again for the season it moves to, so each page shows what the server says for its own show', async () => {
        watchlist.check.mockImplementation(target => Promise.resolve(target.mediaItemId === 'season-2'));
        openPage('/media/season-1');
        await screen.findByRole('button', { name: 'Add to watchlist' });

        fireEvent.click(await screen.findByRole('button', { name: 'Season 2' }));

        expect(await screen.findByRole('button', { name: 'Remove from watchlist' })).toBeInTheDocument();
        expect(watchlist.check).toHaveBeenCalledWith({ mediaItemId: 'season-2' });
    });
});

describe('a Fix match started from the title page', () => {
    const heat: MediaItem = { id: 'heat', title: 'Heat', type: 'Movie', overview: 'A thief and a detective.', libraryId: 'movies', collectionIds: [] };
    const failed = (id: string): AdminAlertEvent => ({
        severity: 'Warning',
        title: 'Fix match of "Heat" failed',
        message: 'TMDB 949 could not be looked up, so nothing changed: "Heat" keeps its match and everything it had. Try the Fix match again later.',
        contextJson: JSON.stringify({ fixMatchFailed: id }),
        timestamp: '2026-12-29T10:00:00Z',
    });

    it('says the Fix match was queued, then shows the failure when the chosen title could not be looked up', async () => {
        items = { ...items, heat };
        openPage('/media/heat');
        await screen.findByRole('banner');

        await act(async () => { await hub.onMatched?.({ mediaItemId: 'heat', mergedDuplicate: false }); });
        expect(api.alert).toHaveBeenLastCalledWith(expect.objectContaining({ title: 'Fix match queued' }));
        expect(api.alert).not.toHaveBeenCalledWith(expect.objectContaining({ title: 'Match applied' }));

        act(() => hub.adminAlert?.(failed('another-title')));
        expect(api.alert).toHaveBeenCalledTimes(1);

        act(() => hub.adminAlert?.(failed('HEAT')));
        await waitFor(() => expect(api.alert).toHaveBeenLastCalledWith(expect.objectContaining({
            title: 'Fix match of "Heat" failed',
            message: expect.stringContaining('nothing changed'),
        })));
    });

    it('shows no failure for a title whose Fix match was not started on this page', async () => {
        items = { ...items, heat };
        openPage('/media/heat');
        await screen.findByRole('banner');

        act(() => hub.adminAlert?.(failed('heat')));

        expect(api.alert).not.toHaveBeenCalled();
    });
});
