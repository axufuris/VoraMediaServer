import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import { MemoryRouter } from 'react-router-dom';
import { PlayerContext, PlayerTimeContext, type PlayableMedia, type PlayerContextType } from '../../contexts/usePlayer';
import type { IptvChannelVM, IptvPlaylistVM } from '../../api/Iptv/iptvAdminService';
import LiveTvPlayer from './LiveTvPlayer';

type HlsHandler = (event: string, data: { subtitleTracks: string[] }) => void;

const mocks = vi.hoisted(() => ({
    hls: [] as Array<{ handlers: Map<string, HlsHandler> }>,
    isPhone: false,
}));

vi.mock('../../utils/loadHls', () => ({
    loadHls: () => Promise.resolve(class {
        static isSupported = () => true;
        static Events = { MANIFEST_PARSED: 'hlsManifestParsed', SUBTITLE_TRACKS_UPDATED: 'hlsSubtitleTracksUpdated', ERROR: 'hlsError' };
        handlers = new Map<string, HlsHandler>();
        constructor() { mocks.hls.push(this); }
        loadSource = vi.fn();
        attachMedia = vi.fn();
        destroy = vi.fn();
        on(event: string, handler: HlsHandler) { this.handlers.set(event, handler); }
    }),
}));
vi.mock('../../api/Iptv/iptvClientService', () => ({
    iptvClientService: { getPlaylists: vi.fn(), getGuide: vi.fn() },
}));
vi.mock('../../api/Iptv/dvrService', () => ({
    dvrService: { getRecordingSessions: vi.fn(() => Promise.resolve([])), scheduleRecording: vi.fn() },
}));
vi.mock('../../api/Iptv/passthroughService', () => ({
    passthroughService: { startPassthrough: vi.fn(() => Promise.resolve({ url: '/api/iptv/passthrough/abc/index.m3u8' })) },
}));
vi.mock('../../api/Iptv/timeshiftService', () => ({
    timeshiftService: { startTimeshift: vi.fn(), pingTimeshift: vi.fn(), stopTimeshift: vi.fn(), stopTimeshiftBeacon: vi.fn() },
}));
vi.mock('../../api/Users/profileDeviceSettingsService', () => ({
    profileDeviceSettingsService: { getIptvPrefs: vi.fn(() => Promise.resolve('{"favoriteChannels":["news-1"]}')), saveIptvPrefs: vi.fn() },
}));
vi.mock('../../utils/serverVault', () => ({
    serverVault: { getActiveServer: () => ({ id: 'server-1', profileId: 'profile-1' }) },
}));
vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));
vi.mock('../../api/client', async importOriginal => ({
    ...(await importOriginal<typeof import('../../api/client')>()),
    profileIdForServer: () => 'profile-1',
    userIdForServer: () => 'user-1',
}));
vi.mock('../../hooks/useIsPhone', () => ({ useIsPhone: () => mocks.isPhone }));
vi.mock('./useEmbeddedCaptionTracks', () => ({ useEmbeddedCaptionTracks: () => false }));
vi.mock('./useLivePermissions', () => ({ useLivePermissions: () => ({ canTimeshift: false, canRecord: true }) }));
vi.mock('../../dialogs', () => {
    const dialog = { alert: () => Promise.resolve(), confirm: () => Promise.resolve(true), prompt: () => Promise.resolve(null) };
    return { useDialog: () => dialog };
});
vi.mock('../../pages/Client/LiveTv/LiveTvGuide', () => ({ default: () => <div data-testid="guide" /> }));

import { iptvClientService } from '../../api/Iptv/iptvClientService';

const channel: IptvChannelVM = {
    id: 'channel-1', playlistId: 'playlist-1', externalChannelId: 'news-1', name: 'News', streamUrl: 'http://tv/news', isHiddenByAdmin: false, kind: 'Tv',
};

const media: PlayableMedia = {
    id: 'channel-1',
    title: 'News',
    subtitle: 'Live',
    streamUrl: '',
    playbackContextType: 'LiveTv',
    serverId: 'server-1',
} as PlayableMedia;

function player(isMinimized = false): PlayerContextType {
    return {
        currentMedia: media, isPlaying: true, isMinimized, volume: 1, sessionId: null,
        playMedia: vi.fn(), playQueue: vi.fn(), addToQueue: vi.fn(), playNext: vi.fn(), nextTrack: vi.fn(), previousTrack: vi.fn(),
        jumpToQueueIndex: vi.fn(), hasNext: false, hasPrevious: false, queue: [], queueIndex: 0, isShuffled: false, toggleShuffle: vi.fn(),
        repeatMode: 'off', cycleRepeatMode: vi.fn(), togglePlayPause: vi.fn(), seek: vi.fn(), skipForward: vi.fn(), skipBackward: vi.fn(),
        setMinimized: vi.fn(), isFullscreen: false, toggleFullscreen: vi.fn(), setFullscreen: vi.fn(), closePlayer: vi.fn(() => Promise.resolve()),
        setVolume: vi.fn(), changeStreams: vi.fn(() => Promise.resolve()), videoRef: { current: null }, radioSeed: null, radioLabel: null,
        startRadio: vi.fn(), getAudioAnalyser: () => null, playIfWanted: vi.fn(), holdPlayWish: vi.fn(),
    };
}

const renderPlayer = (context: PlayerContextType) => render(
    <MemoryRouter>
        <PlayerContext.Provider value={context}>
            <PlayerTimeContext.Provider value={{ currentTime: 0, duration: 0 }}>
                <div data-vora-client="">
                    <LiveTvPlayer />
                </div>
            </PlayerTimeContext.Provider>
        </PlayerContext.Provider>
    </MemoryRouter>,
);

function GuideWithMiniPlayer({ onToggle }: { onToggle: () => void }) {
    const [base] = useState(() => player(true));
    const [isMinimized, setMinimized] = useState(true);
    const [isPlaying, setPlaying] = useState(true);
    const [togglePlayPause] = useState(() => () => { setPlaying(playing => !playing); onToggle(); });
    return (
        <MemoryRouter>
            <PlayerContext.Provider value={{ ...base, isMinimized, isPlaying, setMinimized, togglePlayPause }}>
                <PlayerTimeContext.Provider value={{ currentTime: 0, duration: 0 }}>
                    <div data-vora-client="">
                        <input aria-label="Search the guide" />
                        <span data-testid="start-from-page" onClick={() => setMinimized(false)} />
                        <span data-testid="minimize-from-page" onClick={() => setMinimized(true)} />
                        <LiveTvPlayer />
                    </div>
                </PlayerTimeContext.Provider>
            </PlayerContext.Provider>
        </MemoryRouter>
    );
}

const fills = (button: HTMLElement) =>
    [button.getAttribute('aria-label') || button.getAttribute('title') || button.textContent, button.classList.contains('vora-focus-fill') || button.classList.contains('vora-play-button')];

const textTracks = Object.assign(new EventTarget(), { length: 0 });
Object.defineProperty(HTMLMediaElement.prototype, 'textTracks', { configurable: true, get: () => textTracks });

beforeEach(() => {
    vi.clearAllMocks();
    mocks.hls.length = 0;
    mocks.isPhone = false;
    const now = Date.now();
    vi.mocked(iptvClientService.getPlaylists).mockResolvedValue([{ id: 'playlist-1', name: 'Antenna', channels: [channel] } as IptvPlaylistVM]);
    vi.mocked(iptvClientService.getGuide).mockResolvedValue({
        'news-1': [{ id: 'program-1', channelId: 'news-1', title: 'Evening News', startTime: new Date(now - 600000).toISOString(), endTime: new Date(now + 600000).toISOString(), contentRating: '' }],
    });
});

describe('focus in the Live TV player', () => {
    it('fills every control of the full-screen chrome, Play mixing its own fill, and keeps Favorite and CC showing their state through the fill', async () => {
        renderPlayer(player());
        await waitFor(() => expect(screen.getByRole('button', { name: 'Remove from favorites' })).toBeInTheDocument());
        await waitFor(() => expect(screen.getByRole('button', { name: 'Record' })).toBeInTheDocument());
        await waitFor(() => expect(mocks.hls).toHaveLength(1));
        act(() => mocks.hls[0].handlers.get('hlsSubtitleTracksUpdated')?.('hlsSubtitleTracksUpdated', { subtitleTracks: ['cc1'] }));

        for (const name of ['Close player', 'Minimize to mini-player', 'Previous channel', 'Next channel', 'Remove from favorites', 'Record', 'CC', 'Guide', 'Info']) {
            const button = screen.getByRole('button', { name });
            expect(fills(button)).toEqual([expect.anything(), true]);
            expect([name, button.style.color, button.style.border, button.style.background]).toEqual([name, '', '', '']);
        }
        for (const button of screen.getAllByRole('button')) expect(fills(button)[1]).toBe(true);
        expect(screen.getByRole('button', { name: 'Pause' })).toHaveClass('vora-play-button');
        expect(screen.getByRole('button', { name: 'Remove from favorites' }).querySelector('svg')).toHaveAttribute('fill', 'currentColor');

        const cc = screen.getByRole('button', { name: 'CC' });
        expect(cc).toHaveAttribute('aria-pressed', 'false');
        expect(cc).not.toHaveClass('underline');
        fireEvent.click(cc);
        expect(cc).toHaveAttribute('aria-pressed', 'true');
        expect(cc).toHaveClass('underline');
    });

    it('fills the guide overlay\'s Close and leaves the picture beside it to its ring', async () => {
        renderPlayer(player());
        fireEvent.click(await screen.findByRole('button', { name: 'Guide' }));

        expect(screen.getByRole('button', { name: /^Close/ })).toHaveClass('vora-focus-fill');
        expect(screen.getByRole('button', { name: 'Back to the player' })).not.toHaveClass('vora-focus-fill');
    });

    it('fills every control of the mini bar, and keeps only Play and Close on a phone', async () => {
        renderPlayer(player(true));
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());

        for (const button of screen.getAllByRole('button')) expect(fills(button)[1]).toBe(true);
        expect(screen.getByRole('button', { name: 'Previous channel' })).toHaveClass('max-md:hidden');
        expect(screen.getByRole('button', { name: 'Next channel' })).toHaveClass('max-md:hidden');
        expect(screen.getByRole('button', { name: 'Expand player' }).parentElement).toHaveClass('max-md:hidden');
        expect(screen.getByRole('button', { name: 'Pause' }).closest('.max-md\\:hidden')).toBeNull();
        expect(screen.getByRole('button', { name: 'Close player' }).closest('.max-md\\:hidden')).toBeNull();
    });

    it('gives the mini bar one Expand player stop at each width: the picture on a phone, where the chevron is hidden, and the chevron from tablet width up, where a click on the picture still opens the player', async () => {
        const inPhoneBar = (element: HTMLElement) => element.closest('.max-md\\:hidden') === null;
        for (const isPhone of [true, false]) {
            mocks.isPhone = isPhone;
            const context = player(true);
            const { unmount } = renderPlayer(context);
            await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());

            const expand = [...document.querySelectorAll<HTMLButtonElement>('button[aria-label="Expand player"]')];
            const picture = expand.find(inPhoneBar);
            const chevron = expand.find(button => !inPhoneBar(button));
            if (!picture || !chevron) throw new Error('missing an Expand player button');
            expect(picture.tagName).toBe('BUTTON');
            expect(picture).not.toHaveClass('vora-focus-fill');
            expect([isPhone, picture.tabIndex, picture.getAttribute('aria-hidden'), picture.title]).toEqual([isPhone, isPhone ? 0 : -1, isPhone ? null : 'true', 'Expand player']);
            const named = screen.getAllByRole('button', { name: 'Expand player' }).filter(button => !isPhone || inPhoneBar(button));
            expect([isPhone, named]).toEqual([isPhone, [isPhone ? picture : chevron]]);
            for (const button of screen.getAllByRole('button').filter(button => button !== picture)) expect(fills(button)[1]).toBe(true);

            fireEvent.click(picture);
            expect(context.setMinimized).toHaveBeenCalledWith(false);
            unmount();
        }
    });

    it.each(['picture', 'chevron'] as const)('moves focus from the guide search into the full player when the mini bar\'s %s opens it at desktop width, so Space plays and pauses instead of typing', async opener => {
        const user = userEvent.setup();
        const onToggle = vi.fn();
        render(<GuideWithMiniPlayer onToggle={onToggle} />);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());

        const search = screen.getByRole('textbox', { name: 'Search the guide' });
        await user.click(search);
        await user.keyboard('news');
        const expand = [...document.querySelectorAll<HTMLButtonElement>('button[aria-label="Expand player"]')];
        const button = expand.find(found => (found.closest('.max-md\\:hidden') === null) === (opener === 'picture'));
        if (!button) throw new Error(`no ${opener} in the mini bar`);
        const tookFocus = vi.fn();
        button.addEventListener('focus', tookFocus);

        await user.click(button);

        expect(tookFocus).toHaveBeenCalledTimes(opener === 'picture' ? 0 : 1);
        expect(button.isConnected).toBe(false);
        const pause = screen.getByRole('button', { name: 'Pause' });
        expect(pause).toHaveFocus();
        expect(search).not.toHaveFocus();

        await user.keyboard(' ');
        expect(onToggle).toHaveBeenCalledTimes(1);
        expect(search).toHaveValue('news');
        expect(screen.getByRole('button', { name: 'Play' })).toHaveFocus();
    });

    it('leaves focus in the guide search when the player opens from the page rather than the mini bar', async () => {
        const user = userEvent.setup();
        const onToggle = vi.fn();
        render(<GuideWithMiniPlayer onToggle={onToggle} />);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());

        const search = screen.getByRole('textbox', { name: 'Search the guide' });
        await user.click(search);
        await user.keyboard('news');
        fireEvent.click(screen.getByTestId('start-from-page'));

        expect(screen.getByRole('button', { name: 'Minimize to mini-player' })).toBeInTheDocument();
        expect(search).toHaveFocus();
        await user.keyboard(' ');
        expect(search).toHaveValue('news ');
        expect(onToggle).not.toHaveBeenCalled();
    });

    it('keeps focus in the player when the mini bar opens it onto the guide, which hides the full Play button', async () => {
        const user = userEvent.setup();
        render(<GuideWithMiniPlayer onToggle={vi.fn()} />);
        await waitFor(() => expect(screen.getByRole('button', { name: 'Close player' })).toBeInTheDocument());
        fireEvent.click(screen.getByTestId('start-from-page'));
        await user.click(screen.getByRole('button', { name: 'Guide' }));
        expect(screen.getByTestId('guide')).toBeInTheDocument();
        fireEvent.click(screen.getByTestId('minimize-from-page'));
        const search = screen.getByRole('textbox', { name: 'Search the guide' });
        await user.click(search);

        const chevron = [...document.querySelectorAll<HTMLButtonElement>('button[aria-label="Expand player"]')].find(found => found.closest('.max-md\\:hidden') !== null);
        if (!chevron) throw new Error('no chevron in the mini bar');
        await user.click(chevron);

        const fullPlayer = document.querySelector<HTMLElement>('[data-vora-full-player]');
        expect(fullPlayer).not.toBeNull();
        expect(screen.queryByRole('button', { name: 'Pause' })).toBeNull();
        expect(fullPlayer).toHaveFocus();
        expect(search).not.toHaveFocus();
    });

    it('starts the channel through playIfWanted once the stream is parsed, never by autoplay', async () => {
        const context = player();
        renderPlayer(context);
        await waitFor(() => expect(mocks.hls).toHaveLength(1));

        expect(document.querySelector('video')).not.toHaveAttribute('autoplay');
        expect(context.playIfWanted).not.toHaveBeenCalled();
        act(() => mocks.hls[0].handlers.get('hlsManifestParsed')?.('hlsManifestParsed', { subtitleTracks: [] }));

        expect(context.playIfWanted).toHaveBeenCalledTimes(1);
        expect(context.playIfWanted).toHaveBeenCalledWith(document.querySelector('video'));
    });
});
