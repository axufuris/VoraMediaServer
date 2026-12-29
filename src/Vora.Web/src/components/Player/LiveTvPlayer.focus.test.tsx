import { beforeEach, describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { PlayerContext, PlayerTimeContext, type PlayableMedia, type PlayerContextType } from '../../contexts/usePlayer';
import type { IptvChannelVM, IptvPlaylistVM } from '../../api/Iptv/iptvAdminService';
import LiveTvPlayer from './LiveTvPlayer';

type HlsHandler = (event: string, data: { subtitleTracks: string[] }) => void;

const mocks = vi.hoisted(() => ({
    hls: [] as Array<{ handlers: Map<string, HlsHandler> }>,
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
        startRadio: vi.fn(), getAudioAnalyser: () => null, playIfWanted: vi.fn(),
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

const fills = (button: HTMLElement) =>
    [button.getAttribute('aria-label') || button.getAttribute('title') || button.textContent, button.classList.contains('vora-focus-fill') || button.classList.contains('vora-play-button')];

const textTracks = Object.assign(new EventTarget(), { length: 0 });
Object.defineProperty(HTMLMediaElement.prototype, 'textTracks', { configurable: true, get: () => textTracks });

beforeEach(() => {
    vi.clearAllMocks();
    mocks.hls.length = 0;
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
