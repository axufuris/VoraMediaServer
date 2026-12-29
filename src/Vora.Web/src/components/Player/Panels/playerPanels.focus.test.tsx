import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { MediaItem, MediaPart } from '../../../api/Media/mediaService';
import type { IptvChannelVM } from '../../../api/Iptv/iptvAdminService';
import type { IptvProgramDto } from '../../../api/Iptv/iptvClientService';
import type { DeviceCapabilities } from '../../../utils/hardwareScanner';
import { subtitleSearchService } from '../../../api/Media/subtitleSearchService';
import PlayerSettingsPanel from './PlayerSettingsPanel';
import SubtitleTracksPanel from './SubtitleTracksPanel';
import LiveTvRecordModal from './LiveTvRecordModal';
import UpNextOverlay from './UpNextOverlay';
import MediaInfoDialog from '../../Media/MediaInfoDialog';
import GuideProgramModal from '../../Iptv/GuideProgramModal';

vi.mock('../../../api/Media/subtitleSearchService', async importOriginal => ({
    ...(await importOriginal<typeof import('../../../api/Media/subtitleSearchService')>()),
    subtitleSearchService: { search: vi.fn(), download: vi.fn() },
}));

const caps: DeviceCapabilities = {
    videoCodecs: ['h264'], audioCodecs: ['aac'], containers: ['mp4'], maxAudioChannels: 2,
    detectedAudioChannels: 2, pickedAudioChannels: 0, playsAnyAudioLayout: true, canSwitchAudioTracks: false, hlsVideoCodecs: ['h264'],
    clientBandwidthKbps: 100000, requestedClientBitrateKbps: 0, requestedMaxResolution: 1080, requestedMaxWidth: 1920,
    displayWidth: 1920, displayHeight: 1080, measuredBandwidthKbps: 0, supportedHdrFormats: [], maxVideoBitDepth: 8,
};

const part: MediaPart = {
    id: 'p1',
    filePath: '/films/film.mp4',
    videoTracks: [{ id: 'v1', codec: 'h264', width: 1920, height: 1080 }],
    audioTracks: [{ id: 'a1', codec: 'aac', language: 'eng', channels: 2, isDefault: true }],
    subtitleTracks: [{ id: 's1', codec: 'subrip', language: 'eng' }],
} as MediaPart;

const film = { id: 'm1', title: 'Film', mediaParts: [part] } as MediaItem;

const expectEveryButtonFills = (scope: HTMLElement) => {
    const buttons = within(scope).getAllByRole('button');
    expect(buttons.length).toBeGreaterThan(0);
    for (const button of buttons) {
        expect(button.className.split(/\s+/), button.textContent || button.getAttribute('aria-label') || '').toContain('vora-focus-fill');
    }
};

describe('focus in the video and Live TV players\' panels', () => {
    it('fills every button of Playback settings, and leaves its selects to the ring', () => {
        const { container } = render(
            <PlayerSettingsPanel
                mediaDetails={film} selVideo="v1" selAudio="a1" setSelVideo={vi.fn()} setSelAudio={vi.fn()} caps={caps}
                onVideoPartChanged={vi.fn()} onCancel={vi.fn()} onApply={vi.fn()}
            />,
        );

        expectEveryButtonFills(container);
        for (const select of screen.getAllByRole('combobox')) expect(select).not.toHaveClass('vora-focus-fill');
    });

    it('fills every button of Subtitles, its rows and Find subtitles, and keeps the picked row\'s tick and the Subtitles dot through the fill', async () => {
        vi.mocked(subtitleSearchService.search).mockResolvedValue([{
            providerId: 'opensubtitles', providerFileId: 'f1', releaseName: 'Film.2024.1080p', language: 'en', format: 'srt',
            hearingImpaired: false, forced: false, downloadCount: 10, uploader: null, rating: null,
        }]);
        const { container } = render(
            <SubtitleTracksPanel
                mediaDetails={film} activePart={part} selectedSubtitleId="s1" mediaItemId="m1" canFindSubtitles
                onSelect={vi.fn()} onSubtitleDownloaded={vi.fn()} onClose={vi.fn()}
            />,
        );

        expectEveryButtonFills(container);
        expect(screen.getByRole('button', { name: /English/ })).toHaveAttribute('aria-pressed', 'true');
        expect(screen.getByRole('button', { name: /English/ }).querySelector('svg')).not.toBeNull();
        expect(screen.getByRole('button', { name: 'Off' })).toHaveAttribute('aria-pressed', 'false');

        fireEvent.click(screen.getByRole('button', { name: 'Find subtitles online' }));
        fireEvent.click(screen.getByRole('button', { name: 'Search' }));

        expect(await screen.findByRole('button', { name: 'Download' })).toHaveClass('vora-focus-fill');
        expectEveryButtonFills(container);
    });

    it('fills every button of the Record dialog, the danger button and the primary one included', () => {
        const { container } = render(
            <LiveTvRecordModal
                channel={{ id: 'c1', name: 'News' } as IptvChannelVM}
                program={{ id: 'p1', title: 'Evening News', startTime: '2026-12-29T18:00:00Z', endTime: '2026-12-29T19:00:00Z' } as IptvProgramDto}
                formatTime={() => '18:00'} recordRetention={0} onChangeRetention={vi.fn()}
                onRecordEpisode={vi.fn()} onRecordSeries={vi.fn()} onCancel={vi.fn()}
            />,
        );

        expectEveryButtonFills(container);
        expect(screen.getByRole('button', { name: 'Record series' })).toHaveClass('vora-button-primary');
        expect(screen.getByRole('combobox')).not.toHaveClass('vora-focus-fill');
    });

    it('fills Up next\'s close and Cancel, and leaves the tiles to their ring', () => {
        render(
            <MemoryRouter>
                <UpNextOverlay
                    currentMedia={{ title: 'The First One' }}
                    upNextData={{ nextItem: { id: 'ep-2', title: 'The Second One', type: 'Episode', tvShowTitle: 'A Show', seasonNumber: 1, episodeNumber: 2 }, relatedLists: [] }}
                    onPlayNext={vi.fn(() => Promise.resolve())} onClose={vi.fn()} autoPlay secondsLeft={20} onCancelAutoPlay={vi.fn()}
                />
            </MemoryRouter>,
        );

        expect(screen.getByRole('button', { name: 'Close up-next overlay' })).toHaveClass('vora-focus-fill');
        expect(screen.getByRole('button', { name: 'Cancel' })).toHaveClass('vora-focus-fill');
        expect(screen.getByRole('button', { name: 'Close up-next overlay' })).not.toHaveAttribute('style');
    });

    it('fills every button of the guide\'s programme dialog, Record series keeping its accent through a class rather than an inline style', () => {
        const { container } = render(
            <GuideProgramModal
                channel={{ id: 'c1', name: 'News' } as IptvChannelVM}
                program={{ id: 'p1', title: 'Late News', startTime: new Date(Date.now() + 3600000).toISOString(), endTime: new Date(Date.now() + 7200000).toISOString() } as IptvProgramDto}
                canRecord formatTimeRange={() => '22:00'} onPlay={vi.fn()} onRecordEpisode={vi.fn()} onRecordSeries={vi.fn()} onCancel={vi.fn()}
                onToggleReminder={vi.fn()}
            />,
        );

        expectEveryButtonFills(container);
        expect(screen.getByRole('button', { name: 'Remind me' })).toBeInTheDocument();
        const series = screen.getByRole('button', { name: 'Record series' });
        expect(series).toHaveAttribute('data-tone', 'accent');
        expect(series).not.toHaveAttribute('style');
        const episode = screen.getByRole('button', { name: 'Record this episode' });
        expect(episode).not.toHaveAttribute('style');
        expect(episode).toHaveAttribute('data-filled', 'true');
        expect(episode).toHaveAttribute('data-tone', 'danger');
    });

    it('fills Playback info\'s close', () => {
        render(<MediaInfoDialog title="Playback info" parts={[part]} placement="absolute" onClose={vi.fn()} />);

        expect(screen.getByRole('button', { name: 'Close' })).toHaveClass('vora-focus-fill');
    });
});
