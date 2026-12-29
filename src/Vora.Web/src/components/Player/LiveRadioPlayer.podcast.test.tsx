import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import LiveRadioPlayer from './LiveRadioPlayer';
import type { PlayableMedia } from '../../contexts/usePlayer';
import { serverVault, type VoraServer } from '../../utils/serverVault';
import { SleepTimerContext, type SleepTimerContextType } from '../../contexts/useSleepTimer';
import type { ReactNode } from 'react';

const mocks = vi.hoisted(() => ({
    saveEpisodeState: vi.fn(),
    resolveEpisodeAudio: vi.fn(),
    media: null as PlayableMedia | null,
    video: { current: null as HTMLVideoElement | null },
    isPlaying: true,
    isMinimized: true,
    setMinimized: vi.fn(),
    setFullscreen: vi.fn(),
    isFullscreen: false,
    isPhone: false,
    playIfWanted: vi.fn(),
    holdPlayWish: () => ({ release: () => { }, giveUp: () => { } }),
    startPassthrough: vi.fn(),
}));

vi.mock('../../api/Podcasts/podcastService', () => ({ podcastService: { saveEpisodeState: mocks.saveEpisodeState, resolveEpisodeAudio: mocks.resolveEpisodeAudio } }));
vi.mock('../../api/Iptv/iptvClientService', () => ({ iptvClientService: { getPlaylists: () => Promise.resolve([]) } }));
vi.mock('../../api/Iptv/passthroughService', () => ({ passthroughService: { startPassthrough: mocks.startPassthrough } }));
vi.mock('./useLivePermissions', () => ({ useLivePermissions: () => ({ canTimeshift: false, canRecord: false }) }));
vi.mock('../../hooks/useIsPhone', () => ({ useIsPhone: () => mocks.isPhone }));
vi.mock('../../contexts/usePlayer', () => ({
    usePlayer: () => ({
        currentMedia: mocks.media,
        isPlaying: mocks.isPlaying,
        isMinimized: mocks.isMinimized,
        volume: 1,
        videoRef: mocks.video,
        togglePlayPause: () => { },
        setMinimized: mocks.setMinimized,
        closePlayer: () => { },
        setVolume: () => { },
        playMedia: () => { },
        skipForward: () => { },
        skipBackward: () => { },
        seek: () => { },
        nextTrack: () => { },
        previousTrack: () => { },
        hasNext: false,
        hasPrevious: false,
        setFullscreen: mocks.setFullscreen,
        isFullscreen: mocks.isFullscreen,
        playIfWanted: mocks.playIfWanted,
        holdPlayWish: mocks.holdPlayWish,
    }),
    usePlayerTime: () => ({ currentTime: 0, duration: 0 }),
}));

let sleep: SleepTimerContextType = { sleepTimer: null, lastMinutes: 30, startSleepTimer: () => { }, cancelSleepTimer: () => { } };
const withSleepTimer = ({ children }: { children: ReactNode }) => <SleepTimerContext.Provider value={sleep}>{children}</SleepTimerContext.Provider>;

const server = (id: string, name: string): VoraServer =>
    ({ id, name, url: `https://${id}.example.com`, token: `tok-${id}`, profileId: `prof-${id}`, isAdmin: false });

const episodeFrom = (serverId?: string): PlayableMedia => ({
    id: 'garden-27',
    title: 'Planting garlic',
    subtitle: 'Gardening Hour',
    streamUrl: 'https://cdn.example.com/garden-27.mp3',
    serverId,
    container: 'audio',
    playbackContextType: 'Podcast',
});

const pauseAt = (seconds: number) => {
    const video = mocks.video.current;
    if (!video) throw new Error('no video element');
    Object.defineProperty(video, 'currentTime', { value: seconds, configurable: true, writable: true });
    video.dispatchEvent(new Event('pause'));
};

beforeEach(() => {
    localStorage.clear();
    serverVault.addOrUpdateServer(server('home', 'Home'));
    serverVault.addOrUpdateServer(server('cabin', 'Cabin'));
    serverVault.setActiveServerId('home');
    vi.spyOn(HTMLMediaElement.prototype, 'load').mockImplementation(() => { });
    vi.spyOn(HTMLMediaElement.prototype, 'play').mockImplementation(() => Promise.resolve());
    mocks.saveEpisodeState.mockResolvedValue(undefined);
    mocks.startPassthrough.mockImplementation(() => new Promise(() => { }));
    mocks.video.current = document.createElement('video');
});

afterEach(() => {
    cleanup();
    vi.useRealTimers();
    mocks.isPlaying = true;
    mocks.isMinimized = true;
    mocks.isFullscreen = false;
    mocks.isPhone = false;
    vi.restoreAllMocks();
    mocks.saveEpisodeState.mockReset();
    mocks.resolveEpisodeAudio.mockReset();
    mocks.setMinimized.mockReset();
    mocks.setFullscreen.mockReset();
    mocks.playIfWanted.mockReset();
    mocks.startPassthrough.mockReset();
});

describe('LiveRadioPlayer podcast progress', () => {
    it('saves progress on the server the episode came from', () => {
        mocks.media = episodeFrom('cabin');
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        pauseAt(42);

        expect(mocks.saveEpisodeState).toHaveBeenCalledWith('garden-27', 42, undefined, 'cabin');
    });

    it('saves on the active server when the episode names none', () => {
        mocks.media = episodeFrom(undefined);
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        pauseAt(42);

        expect(mocks.saveEpisodeState).toHaveBeenCalledWith('garden-27', 42, undefined, 'home');
    });
});

// The Boyscast's enclosure is podtrac -> pscrb.fm -> clrtpod.com -> mgln.ai ->
// arttrk.com -> prfx.byspotify.com -> traffic.libsyn.com -> the file. Behind
// uBlock Origin the request dies at arttrk.com and the element reports a media
// error; the episode used to sit there, never starting and never saying why.
describe('LiveRadioPlayer podcast address fallback', () => {
    const resolved = 'https://delivery-edge.libsyn.com/shows/547682/items/43744024/ep375.mp3';
    const ERROR = /This episode could not be played/;

    const failLoad = () => {
        const video = mocks.video.current;
        if (!video) throw new Error('no video element');
        video.dispatchEvent(new Event('error'));
        return video;
    };

    it('plays where the server says the redirects end when the feed address fails', async () => {
        mocks.resolveEpisodeAudio.mockResolvedValue(resolved);
        mocks.media = episodeFrom('cabin');
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        const video = failLoad();

        await waitFor(() => expect(video.src).toBe(resolved));
        expect(mocks.resolveEpisodeAudio).toHaveBeenCalledWith('garden-27', 'cabin');
        expect(screen.queryByText(ERROR)).toBeNull();
    });

    it('says the episode could not be played when the resolved address fails too', async () => {
        mocks.resolveEpisodeAudio.mockResolvedValue(resolved);
        mocks.media = episodeFrom('home');
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        const video = failLoad();
        await waitFor(() => expect(video.src).toBe(resolved));
        failLoad();

        expect(await screen.findByText(ERROR)).toBeTruthy();
        expect(mocks.resolveEpisodeAudio).toHaveBeenCalledTimes(1);
    });

    it('says so when the server cannot resolve the address either', async () => {
        mocks.resolveEpisodeAudio.mockRejectedValue(new Error('502'));
        mocks.media = episodeFrom('home');
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        failLoad();

        expect(await screen.findByText(ERROR)).toBeTruthy();
    });

    it('does not retry an address the server resolves to itself', async () => {
        mocks.resolveEpisodeAudio.mockResolvedValue('https://cdn.example.com/garden-27.mp3');
        mocks.media = episodeFrom('home');
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        const video = failLoad();

        expect(await screen.findByText(ERROR)).toBeTruthy();
        expect(video.src).toBe('https://cdn.example.com/garden-27.mp3');
    });

    it('leaves music to its own stream', () => {
        mocks.media = { ...episodeFrom('home'), playbackContextType: 'Music' };
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        failLoad();

        expect(mocks.resolveEpisodeAudio).not.toHaveBeenCalled();
    });
});

// Music connects the element to the EQ's Web Audio graph for good, and an
// episode from another site played through it comes out silent.
describe('LiveRadioPlayer audio element', () => {
    it('gives an episode a new element after music', () => {
        mocks.media = { ...episodeFrom('home'), id: 'track-1', playbackContextType: 'Music' };
        const { rerender } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });
        const musicElement = mocks.video.current;

        mocks.media = episodeFrom('home');
        rerender(<LiveRadioPlayer />);

        expect(mocks.video.current).toBeInstanceOf(HTMLVideoElement);
        expect(mocks.video.current).not.toBe(musicElement);
    });

    it('keeps the element from one episode to the next', () => {
        mocks.media = episodeFrom('home');
        const { rerender } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });
        const first = mocks.video.current;

        mocks.media = { ...episodeFrom('home'), id: 'garden-28' };
        rerender(<LiveRadioPlayer />);

        expect(mocks.video.current).toBe(first);
    });
});

describe('LiveRadioPlayer starting the stream', () => {
    const station: PlayableMedia = { id: 'kexp', title: 'KEXP', streamUrl: 'https://example.test/kexp', playbackContextType: 'LiveRadio' };

    it('leaves the element without autoplay and asks the player to start a song or an episode on its metadata, so a Pause made while it loaded holds', () => {
        for (const media of [{ ...episodeFrom('home'), id: 'track-1', playbackContextType: 'Music' }, episodeFrom('home')]) {
            mocks.media = media;
            const { unmount } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });
            const video = mocks.video.current;
            if (!video) throw new Error('no video element');
            expect([media.id, video.autoplay]).toEqual([media.id, false]);
            expect(mocks.playIfWanted).not.toHaveBeenCalled();

            video.dispatchEvent(new Event('loadedmetadata'));
            expect(mocks.playIfWanted).toHaveBeenCalledExactlyOnceWith(video);
            expect(HTMLMediaElement.prototype.play).not.toHaveBeenCalled();
            mocks.playIfWanted.mockReset();
            unmount();
        }
    });

    it('asks the player again when an episode falls back to its host, and on every station attach, never playing the element itself', async () => {
        mocks.media = episodeFrom('home');
        mocks.resolveEpisodeAudio.mockResolvedValue('https://host.example.test/garden-27.mp3');
        const { unmount } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });
        const video = mocks.video.current;
        if (!video) throw new Error('no video element');
        video.dispatchEvent(new Event('error'));
        await waitFor(() => expect(video.getAttribute('src')).toBe('https://host.example.test/garden-27.mp3'));
        video.dispatchEvent(new Event('loadedmetadata'));
        expect(mocks.playIfWanted).toHaveBeenCalledExactlyOnceWith(video);
        unmount();

        mocks.playIfWanted.mockReset();
        mocks.startPassthrough.mockResolvedValue({ url: '/api/iptv/passthrough/kexp.mp3', streamType: 'audio' });
        mocks.media = station;
        const { rerender } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });
        await waitFor(() => expect(mocks.playIfWanted).toHaveBeenCalledOnce());
        mocks.media = { ...station, streamUrl: 'https://example.test/kexp-2' };
        rerender(<LiveRadioPlayer />);
        await waitFor(() => expect(mocks.playIfWanted).toHaveBeenCalledTimes(2));
        expect(HTMLMediaElement.prototype.play).not.toHaveBeenCalled();
    });

    it('stops waiting for a station paused while it tunes in, and waits again from Play', async () => {
        vi.useFakeTimers();
        mocks.media = station;
        mocks.isMinimized = false;
        const { rerender } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });
        await act(async () => { await Promise.resolve(); });
        expect(screen.getByText('Tuning in…')).toBeInTheDocument();

        mocks.isPlaying = false;
        rerender(<LiveRadioPlayer />);
        expect(screen.queryByText('Tuning in…')).toBeNull();
        act(() => { vi.advanceTimersByTime(60_000); });
        expect(screen.queryByText(/not responding/)).toBeNull();

        mocks.isPlaying = true;
        rerender(<LiveRadioPlayer />);
        expect(screen.getByText('Tuning in…')).toBeInTheDocument();
        act(() => { vi.advanceTimersByTime(19_000); });
        expect(screen.queryByText(/not responding/)).toBeNull();
        act(() => { vi.advanceTimersByTime(1_000); });
        expect(screen.getByText('This station is not responding. Try another station.')).toBeInTheDocument();
    });

    it('still says a station that never answers is not responding after 20 seconds of playing', async () => {
        vi.useFakeTimers();
        mocks.media = station;
        mocks.isMinimized = false;
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });
        await act(async () => { await Promise.resolve(); });
        act(() => { vi.advanceTimersByTime(20_000); });
        expect(screen.getByText('This station is not responding. Try another station.')).toBeInTheDocument();
    });
});

describe('LiveRadioPlayer mini bar', () => {
    afterEach(() => {
        sleep = { ...sleep, sleepTimer: null };
    });

    it('shows no sleep badge without a timer', () => {
        mocks.media = episodeFrom('home');
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        expect(screen.queryByRole('timer')).toBeNull();
    });

    it('shows the time left as a moon badge, End of track for a podcast stopping after this one, and 0:00 through the fade', () => {
        vi.useFakeTimers();
        mocks.media = episodeFrom('home');
        sleep = { ...sleep, sleepTimer: { kind: 'duration', minutes: 15, endsAt: Date.now() + 15 * 60_000 } };
        const { rerender } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        const badge = screen.getByRole('timer');
        expect(badge).toHaveTextContent('Sleep timer 15:00');
        expect(badge).not.toHaveAttribute('aria-label');
        expect(within(badge).getByText('Sleep timer')).toHaveClass('sr-only');
        expect(badge.querySelector('.max-md\\:sr-only')).toBeNull();

        sleep = { ...sleep, sleepTimer: { kind: 'endOfTrack' } };
        rerender(<LiveRadioPlayer />);
        expect(screen.getByRole('timer')).toHaveTextContent('End of track');
        expect(screen.getByRole('timer')).not.toHaveTextContent('episode');
        expect(screen.getByRole('timer').querySelector('.max-md\\:sr-only')).toBeNull();

        sleep = { ...sleep, sleepTimer: { kind: 'duration', minutes: 15, endsAt: Date.now() - 4000 } };
        rerender(<LiveRadioPlayer />);
        expect(screen.getByRole('timer')).toHaveTextContent('Sleep timer 0:00');
        expect(screen.getByRole('timer')).not.toHaveTextContent('Stopping');
    });

    it('keeps the badge tight on a phone, so the title keeps its room, and drops whole seconds as the other apps do', () => {
        vi.useFakeTimers();
        mocks.media = episodeFrom('home');
        sleep = { ...sleep, sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() + 30 * 60_000 } };
        render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

        const badge = screen.getByRole('timer');
        expect(badge).toHaveClass('shrink-0', 'max-md:px-1.5', 'max-md:gap-0.5');
        expect(badge.querySelector('svg')).toHaveClass('shrink-0');
        act(() => { vi.advanceTimersByTime(1000); });
        expect(badge).toHaveTextContent('Sleep timer 29:59');
        act(() => { vi.advanceTimersByTime(30 * 60_000 - 1500); });
        expect(badge).toHaveTextContent('Sleep timer 0:00');
    });

    it('shows only the badge, Play and Close beside the title on a phone, as the other apps do, so the title keeps its room', () => {
        vi.useFakeTimers();
        sleep = { ...sleep, sleepTimer: { kind: 'duration', minutes: 30, endsAt: Date.now() + 30 * 60_000 } };
        const station: PlayableMedia = { id: 'kexp', title: 'KEXP', streamUrl: 'https://example.test/kexp', playbackContextType: 'LiveRadio' };
        const song: PlayableMedia = { ...episodeFrom('home'), id: 'track-1', playbackContextType: 'Music' };
        const onPhone = (element: HTMLElement) => element.closest('.max-md\\:hidden') === null;
        mocks.isPhone = true;

        for (const media of [song, station, episodeFrom('home')]) {
            mocks.media = media;
            const { unmount } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

            const shown = screen.getAllByRole('button').filter(onPhone).map(button => button.getAttribute('aria-label') ?? button.getAttribute('title'));
            expect([media.id, shown]).toEqual([media.id, ['Expand player', 'Pause', 'Close player']]);
            expect(onPhone(screen.getByRole('timer'))).toBe(true);
            expect(screen.getAllByRole('button', { name: 'Expand player' })).toHaveLength(2);
            unmount();
        }
    });

    it('opens the player from the artwork with the keyboard on a phone, where the expand button is hidden', async () => {
        mocks.isPhone = true;
        const user = userEvent.setup();
        const station: PlayableMedia = { id: 'kexp', title: 'KEXP', streamUrl: 'https://example.test/kexp', playbackContextType: 'LiveRadio' };
        const song: PlayableMedia = { ...episodeFrom('home'), id: 'track-1', playbackContextType: 'Music', posterUrl: 'https://example.test/cover.jpg' };

        for (const media of [song, station, episodeFrom('home')]) {
            mocks.media = media;
            mocks.setMinimized.mockReset();
            mocks.setFullscreen.mockReset();
            const { unmount } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

            const artwork = screen.getAllByRole('button', { name: 'Expand player' }).find(button => button.closest('.max-md\\:hidden') === null);
            if (!artwork) throw new Error('no artwork button on a phone');
            expect(artwork).toHaveAttribute('type', 'button');

            await user.tab();
            expect(artwork).toHaveFocus();
            await user.keyboard('{Enter}');
            if (media.playbackContextType === 'Music') expect(mocks.setFullscreen).toHaveBeenCalledWith(true);
            else expect(mocks.setMinimized).toHaveBeenCalledWith(false);
            unmount();
        }
    });

    it('gives the keyboard one Expand player stop at each width: the artwork on a phone, the chevron from tablet width up, where the artwork still opens the player on a click, and the player it opens takes focus', async () => {
        const user = userEvent.setup();
        const inPhoneBar = (element: HTMLElement) => element.closest('.max-md\\:hidden') === null;
        const station: PlayableMedia = { id: 'kexp', title: 'KEXP', streamUrl: 'https://example.test/kexp', playbackContextType: 'LiveRadio' };
        const song: PlayableMedia = { ...episodeFrom('home'), id: 'track-1', playbackContextType: 'Music' };

        for (const isPhone of [true, false]) {
            for (const media of [song, station, episodeFrom('home')]) {
                mocks.isPhone = isPhone;
                mocks.media = media;
                mocks.isMinimized = true;
                mocks.isFullscreen = false;
                mocks.setMinimized.mockReset();
                mocks.setFullscreen.mockReset();
                mocks.setMinimized.mockImplementation((minimized: boolean) => { mocks.isMinimized = minimized; });
                mocks.setFullscreen.mockImplementation((fullscreen: boolean) => { mocks.isFullscreen = fullscreen; });
                const { rerender, unmount } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

                const expand = [...document.querySelectorAll<HTMLButtonElement>('button[aria-label="Expand player"]')];
                const artwork = expand.find(inPhoneBar);
                const chevron = expand.find(button => !inPhoneBar(button));
                if (!artwork || !chevron) throw new Error('missing an Expand player button');
                const stops = expand.filter(button => button.tabIndex >= 0 && (!isPhone || inPhoneBar(button)));
                expect([isPhone, media.id, stops]).toEqual([isPhone, media.id, [isPhone ? artwork : chevron]]);
                expect([isPhone, artwork.tabIndex, artwork.getAttribute('aria-hidden'), artwork.title]).toEqual([isPhone, isPhone ? 0 : -1, isPhone ? null : 'true', 'Expand player']);
                const named = screen.getAllByRole('button', { name: 'Expand player' }).filter(button => !isPhone || inPhoneBar(button));
                expect([isPhone, media.id, named]).toEqual([isPhone, media.id, [isPhone ? artwork : chevron]]);

                await user.click(artwork);
                if (media.playbackContextType === 'Music') expect(mocks.setFullscreen).toHaveBeenCalledWith(true);
                else expect(mocks.setMinimized).toHaveBeenCalledWith(false);
                rerender(<LiveRadioPlayer />);
                expect([isPhone, media.id, artwork.isConnected]).toEqual([isPhone, media.id, false]);
                if (media.playbackContextType !== 'Music') expect([isPhone, media.id, document.activeElement]).toEqual([isPhone, media.id, screen.getByRole('button', { name: 'Pause' })]);
                unmount();
            }
        }
    });

    it('keeps a click on the artwork from tablet width up from focusing the hidden button, leaving a search box focused until the player it opens takes focus', async () => {
        const user = userEvent.setup();
        const station: PlayableMedia = { id: 'kexp', title: 'KEXP', streamUrl: 'https://example.test/kexp', playbackContextType: 'LiveRadio' };
        const song: PlayableMedia = { ...episodeFrom('home'), id: 'track-1', playbackContextType: 'Music' };
        const page = () => <><input aria-label="Search" /><LiveRadioPlayer /></>;

        for (const media of [song, station, episodeFrom('home')]) {
            mocks.media = media;
            mocks.isMinimized = true;
            mocks.isFullscreen = false;
            mocks.setMinimized.mockReset();
            mocks.setFullscreen.mockReset();
            mocks.setMinimized.mockImplementation((minimized: boolean) => { mocks.isMinimized = minimized; });
            mocks.setFullscreen.mockImplementation((fullscreen: boolean) => { mocks.isFullscreen = fullscreen; });
            const { rerender, unmount } = render(page(), { wrapper: withSleepTimer });

            const search = screen.getByRole('textbox', { name: 'Search' });
            await user.click(search);
            await user.keyboard('kexp');
            const artwork = [...document.querySelectorAll<HTMLButtonElement>('button[aria-label="Expand player"]')].find(button => button.closest('.max-md\\:hidden') === null);
            if (!artwork) throw new Error('no artwork button');
            const tookFocus = vi.fn();
            artwork.addEventListener('focus', tookFocus);

            await user.click(artwork);
            expect([media.id, tookFocus.mock.calls.length, document.activeElement === search]).toEqual([media.id, 0, true]);
            if (media.playbackContextType === 'Music') expect(mocks.setFullscreen).toHaveBeenCalledWith(true);
            else expect(mocks.setMinimized).toHaveBeenCalledWith(false);

            rerender(page());
            if (media.playbackContextType !== 'Music') {
                expect([media.id, document.activeElement]).toEqual([media.id, screen.getByRole('button', { name: 'Pause' })]);
                expect(search).toHaveValue('kexp');
            }
            unmount();
        }
    });

    it('fills its controls with the accent on focus instead of a ring, with no inline colour in the way', () => {
        const station: PlayableMedia = { id: 'kexp', title: 'KEXP', streamUrl: 'https://example.test/kexp', playbackContextType: 'LiveRadio' };
        const song: PlayableMedia = { ...episodeFrom('home'), id: 'track-1', playbackContextType: 'Music' };
        const controls: [PlayableMedia, string[]][] = [
            [station, ['Previous station', 'Next station', 'Mute', 'Close player']],
            [song, ['Previous track', 'Next track', 'Mute', 'Close player']],
            [episodeFrom('home'), ['Back 10s', 'Forward 30s', 'Mute', 'Close player']],
        ];

        for (const [media, names] of controls) {
            mocks.media = media;
            const { unmount } = render(<LiveRadioPlayer />, { wrapper: withSleepTimer });

            for (const name of names) {
                const button = screen.getByRole('button', { name });
                expect([media.id, name, button.classList.contains('vora-focus-fill'), button.style.color]).toEqual([media.id, name, true, '']);
            }
            const chevron = screen.getAllByRole('button', { name: 'Expand player' }).find(button => button.closest('.max-md\\:hidden') !== null);
            expect([media.id, chevron?.classList.contains('vora-focus-fill'), chevron?.style.color]).toEqual([media.id, true, '']);
            const play = screen.getByRole('button', { name: 'Pause' });
            expect([media.id, play.classList.contains('vora-play-button'), play.style.background, play.style.color]).toEqual([media.id, true, '', '']);
            unmount();
        }
    });
});
