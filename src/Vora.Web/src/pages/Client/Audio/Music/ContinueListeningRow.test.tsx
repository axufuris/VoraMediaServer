import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { SmartListEntry } from '../../../../api/Collections/smartListService';
import type { MusicResumeItemVM } from '../../../../api/Music/musicService';

const mocks = vi.hoisted(() => ({
    playMedia: vi.fn(),
    playQueue: vi.fn(),
    getResumeQueue: vi.fn(),
    hideResume: vi.fn(),
    hideEpisode: vi.fn(),
    confirm: vi.fn(),
    alert: vi.fn(),
    hideBook: vi.fn(),
}));

vi.mock('../../../../contexts/usePlayer', () => ({ usePlayer: () => ({ playMedia: mocks.playMedia, playQueue: mocks.playQueue }) }));
vi.mock('../../../../api/Music/musicService', () => ({
    musicService: { getResumeQueue: mocks.getResumeQueue, hideResume: mocks.hideResume, getTrackStreamUrl: (id: string) => `/stream/${id}` },
}));
vi.mock('../../../../api/Podcasts/podcastService', () => ({ podcastService: { hideFromContinueListening: mocks.hideEpisode } }));
vi.mock('../../../../api/Books/bookService', () => ({ bookService: { hideFromContinueListening: mocks.hideBook } }));
vi.mock('../../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: mocks.alert }) }));
vi.mock('../../../../utils/serverVault', () => ({
    serverVault: { getServer: () => ({ id: 's1', url: 'https://vora.test' }), getActiveServer: () => ({ id: 's1', url: 'https://vora.test' }) },
}));

import ContinueListeningRow from './ContinueListeningRow';

class NoopResizeObserver {
    observe() {}
    unobserve() {}
    disconnect() {}
}

const point = (overrides: Partial<MusicResumeItemVM> = {}): MusicResumeItemVM => ({
    kind: 'Playlist', id: 'p1', title: 'Road trip', subtitle: 'Karma Police', artworkUrl: '/cover.jpg', artworkUrls: [], trackCount: 24,
    playedAt: '2026-11-19T20:00:00Z', source: 'Playlist', sourceId: 'p1', trackIndex: 2, ...overrides,
});

const queue = (overrides: Partial<MusicResumeItemVM> = {}): SmartListEntry => {
    const musicResume = point(overrides);
    return { kind: 'MusicResume', id: musicResume.id, title: musicResume.title, subtitle: musicResume.subtitle, imageUrl: musicResume.artworkUrl, musicResume };
};

const episode: SmartListEntry = {
    kind: 'PodcastEpisode',
    id: 'e1',
    title: 'Episode 1',
    subtitle: 'Hard Fork',
    imageUrl: 'https://cdn.test/art.jpg',
    podcastEpisode: {
        id: 'e1', showId: 'sh1', subscriptionId: 'sub1', showTitle: 'Hard Fork', title: 'Episode 1', artworkUrl: 'https://cdn.test/art.jpg',
        audioUrl: 'https://cdn.test/1.mp3', durationSeconds: 1000, positionSeconds: 250, isPlayed: false,
    },
};

const audiobook: SmartListEntry = {
    kind: 'Audiobook',
    id: 'b1',
    title: 'Night Train',
    subtitle: 'Ada Writer',
    imageUrl: '/cover.jpg',
    audiobook: {
        id: 'b1', title: 'Night Train', coverUrl: '/cover.jpg', authors: 'Ada Writer', positionSeconds: 400, lengthSeconds: 1200, secondsLeft: 800,
        progress: 0.33, lastListenedAt: '2026-12-20T20:00:00Z',
    },
};

const renderRow = (entries: SmartListEntry[]) => {
    const onOpenList = vi.fn();
    const onChanged = vi.fn();
    const view = render(<MemoryRouter><ContinueListeningRow entries={entries} serverId="s1" onOpenList={onOpenList} onChanged={onChanged} /></MemoryRouter>);
    return { ...view, onOpenList, onChanged };
};

describe('ContinueListeningRow', () => {
    beforeEach(() => {
        vi.stubGlobal('ResizeObserver', NoopResizeObserver);
        Object.values(mocks).forEach(m => m.mockReset());
        mocks.confirm.mockResolvedValue(true);
        mocks.hideResume.mockResolvedValue(undefined);
        mocks.hideEpisode.mockResolvedValue(undefined);
    });

    it('plays an audiobook straight away and says how much is left', () => {
        renderRow([audiobook]);

        expect(screen.getByText('13 min left')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: /^Night Train/ }));

        expect(mocks.playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'b1', playbackContextType: 'Audiobook', serverId: 's1' }));
    });

    it('takes an audiobook off the row from its menu', async () => {
        mocks.hideBook.mockResolvedValue({});
        const { onChanged } = renderRow([audiobook]);

        fireEvent.contextMenu(screen.getByText('Night Train'));
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Remove from Continue Listening' }));

        await waitFor(() => expect(onChanged).toHaveBeenCalled());
        expect(mocks.hideBook).toHaveBeenCalledWith('b1', 's1');
    });

    it('draws nothing when there is nothing to continue', () => {
        const { container } = renderRow([]);

        expect(container).toBeEmptyDOMElement();
    });

    it('shows an unfinished podcast episode with its show and how far in it is, and plays it on from its place when picked', () => {
        const { container, onOpenList } = renderRow([episode]);

        expect(screen.getByText('Hard Fork')).toBeInTheDocument();
        expect(container.querySelector('[style*="width: 25%"]')).not.toBeNull();
        fireEvent.click(screen.getByRole('button', { name: /Episode 1/ }));

        expect(mocks.playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'e1', playbackContextType: 'Podcast', startPosition: 250, streamUrl: 'https://cdn.test/1.mp3' }));
        expect(mocks.getResumeQueue).not.toHaveBeenCalled();
        expect(onOpenList).not.toHaveBeenCalled();
    });

    it('shows each queue with the song it stopped on, and continues one that has no page of its own', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Album', sourceId: 'al1', index: 0, positionSeconds: 42, tracks: [{ id: 't9', title: 'Airbag', trackNumber: 1, isLiked: false }] });
        renderRow([queue(), queue({ kind: 'Track', id: 't9', title: 'Airbag', subtitle: 'OK Computer', source: 'Album', sourceId: 'al1' })]);

        expect(screen.getByText('Continue Listening')).toBeInTheDocument();
        expect(screen.getByText('Karma Police')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: /Airbag/ }));

        await waitFor(() => expect(mocks.playQueue).toHaveBeenCalledWith([expect.objectContaining({ id: 't9' })], 0, 42));
        expect(mocks.getResumeQueue).toHaveBeenCalledWith('Album', 'al1', 's1', undefined);
    });

    it('opens a playlist, smart playlist, artist or mood on its page, and continues it from its play button', async () => {
        mocks.getResumeQueue.mockResolvedValue({ source: 'Playlist', sourceId: 'p1', index: 0, tracks: [{ id: 't1', title: 'One', trackNumber: 1, isLiked: false }] });
        const { onOpenList } = renderRow([
            queue(),
            queue({ kind: 'SmartPlaylist', id: 's1', title: 'Most played', source: 'SmartPlaylist', sourceId: 's1' }),
            queue({ kind: 'Mix', id: 'k1', title: 'Chill', source: 'Mood', sourceId: 'k1', sourceName: 'Chill' }),
        ]);

        fireEvent.click(screen.getByRole('button', { name: /^Road trip/ }));
        fireEvent.click(screen.getByRole('button', { name: /^Most played/ }));
        fireEvent.click(screen.getByRole('button', { name: /^Chill/ }));

        expect(onOpenList).toHaveBeenNthCalledWith(1, 'Playlist', 'p1');
        expect(onOpenList).toHaveBeenNthCalledWith(2, 'SmartPlaylist', 's1');
        expect(onOpenList).toHaveBeenNthCalledWith(3, 'Mood', 'Chill');
        expect(mocks.getResumeQueue).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: 'Continue Road trip' }));
        await waitFor(() => expect(mocks.playQueue).toHaveBeenCalledTimes(1));
        expect(mocks.getResumeQueue).toHaveBeenCalledWith('Playlist', 'p1', 's1', undefined);
    });

    it('asks the row to reload when a queue has nothing left to play', async () => {
        mocks.getResumeQueue.mockResolvedValue(null);
        const { onChanged } = renderRow([queue({ kind: 'Track', id: 't9', title: 'Airbag', source: 'None', sourceId: null })]);

        fireEvent.click(screen.getByRole('button', { name: /Airbag/ }));

        await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
        expect(mocks.playQueue).not.toHaveBeenCalled();
    });

    it('takes a queue off from its close button without playing it, once the person agrees', async () => {
        const { onChanged } = renderRow([queue()]);

        fireEvent.click(screen.getByRole('button', { name: 'Hide from Continue Listening' }));

        await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
        expect(mocks.hideResume).toHaveBeenCalledWith('Playlist', 'p1', 's1');
        expect(mocks.playQueue).not.toHaveBeenCalled();
    });

    it('takes an episode off from its close button on its own server', async () => {
        const { onChanged } = renderRow([episode]);

        fireEvent.click(screen.getByRole('button', { name: 'Hide from Continue Listening' }));

        await waitFor(() => expect(onChanged).toHaveBeenCalledTimes(1));
        expect(mocks.hideEpisode).toHaveBeenCalledWith('e1', 's1');
        expect(mocks.playMedia).not.toHaveBeenCalled();
    });

    it('leaves the row as it is when the person changes their mind', async () => {
        mocks.confirm.mockResolvedValue(false);
        const { onChanged } = renderRow([queue()]);

        fireEvent.click(screen.getByRole('button', { name: 'Hide from Continue Listening' }));

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledTimes(1));
        expect(mocks.hideResume).not.toHaveBeenCalled();
        expect(onChanged).not.toHaveBeenCalled();
    });
});
