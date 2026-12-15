import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import MusicMoodView from './MusicMoodView';
import BrowseByMoodRow from './BrowseByMoodRow';
import type { ArtistTrackVM, MoodTracksVM } from '../../../../api/Music/musicService';

const mocks = vi.hoisted(() => ({
    getMoodTracks: vi.fn(),
    getMoodShuffle: vi.fn(),
}));

vi.mock('../../../../api/Music/musicService', () => ({
    musicService: { getMoodTracks: mocks.getMoodTracks, getMoodShuffle: mocks.getMoodShuffle },
}));
vi.mock('../../../../components/Collections/AddToPlaylistButton', () => ({ default: () => null }));

const player = vi.hoisted(() => ({
    currentMedia: null as { id: string; playbackContextType: string; musicSource?: { type: string; id: string } } | null,
    isPlaying: false,
    togglePlayPause: vi.fn(),
}));
vi.mock('../../../../contexts/usePlayer', () => ({ usePlayer: () => player }));

const song = (id: string, title: string): ArtistTrackVM => ({
    id,
    title,
    trackNumber: 1,
    albumTitle: `${title} album`,
    albumArtworkUrl: `/${id}.jpg`,
    isLiked: false,
});

const page = (tracks: ArtistTrackVM[], totalCount = tracks.length): MoodTracksVM => ({ mood: 'chill', name: 'Chill', totalCount, tracks });

interface FakeEntry { isIntersecting: boolean; boundingClientRect?: { bottom: number }; rootBounds?: { top: number } }

const watchedElements = () => {
    const watching = new Map<Element, (entries: FakeEntry[]) => void>();
    class FakeObserver {
        callback: (entries: FakeEntry[]) => void;
        constructor(callback: (entries: FakeEntry[]) => void) { this.callback = callback; }
        observe(element: Element) { watching.set(element, this.callback); }
        disconnect() {}
    }
    vi.stubGlobal('IntersectionObserver', FakeObserver);
    return watching;
};

const renderMood = (overrides: { isShuffled?: boolean; resume?: { trackId: string; trackTitle: string; positionSeconds: number }; onResume?: () => void } = {}) => {
    const props = {
        playArtistTrackList: vi.fn(),
        toggleShuffle: vi.fn(),
        onMissing: vi.fn(),
    };
    render(
        <MusicMoodView
            mood="chill"
            refreshKey={0}
            isShuffled={overrides.isShuffled ?? false}
            resume={overrides.resume}
            onResume={overrides.onResume}
            formatDuration={() => '3:00'}
            {...props}
        />,
    );
    return props;
};

describe('MusicMoodView', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => m.mockReset());
        player.currentMedia = null;
        player.isPlaying = false;
        player.togglePlayPause.mockReset();
    });

    it('marks the song playing from this mood and offers Pause instead of Play', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop'), song('t2', 'Roads')]));
        player.currentMedia = { id: 't2', playbackContextType: 'Music', musicSource: { type: 'Mood', id: 'chill' } };
        player.isPlaying = true;
        renderMood();

        const roads = await screen.findByText('Roads');
        expect(roads.closest('[aria-current]')).not.toBeNull();
        expect(screen.getByRole('img', { name: 'Playing' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Pause' }));
        expect(player.togglePlayPause).toHaveBeenCalledTimes(1);
    });

    it('continues where the mood was left from the one Resume button', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop'), song('t2', 'Roads')]));
        const onResume = vi.fn();
        const { playArtistTrackList } = renderMood({ resume: { trackId: 't2', trackTitle: 'Roads', positionSeconds: 80 }, onResume });

        fireEvent.click(await screen.findByRole('button', { name: 'Resume' }));

        expect(onResume).toHaveBeenCalledTimes(1);
        expect(playArtistTrackList).not.toHaveBeenCalled();
        expect(screen.queryByRole('button', { name: 'Play' })).toBeNull();
    });

    it('lists the mood with how many songs have it, most listened first', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop'), song('t2', 'Roads')], 1234));
        renderMood();

        expect(await screen.findByRole('heading', { name: 'Chill' })).toBeInTheDocument();
        expect(screen.getByText('1,234 songs, most listened first')).toBeInTheDocument();
        expect(screen.getByText('Teardrop')).toBeInTheDocument();
        expect(mocks.getMoodTracks).toHaveBeenCalledWith('chill', 0, 100, undefined);
    });

    it('plays the loaded songs from the top, with shuffle off', async () => {
        const tracks = [song('t1', 'Teardrop'), song('t2', 'Roads')];
        mocks.getMoodTracks.mockResolvedValue(page(tracks));
        const { playArtistTrackList, toggleShuffle } = renderMood({ isShuffled: true });

        fireEvent.click(await screen.findByRole('button', { name: 'Play' }));

        expect(toggleShuffle).toHaveBeenCalledTimes(1);
        expect(playArtistTrackList).toHaveBeenCalledWith(tracks, 0, { type: 'Mood', id: 'chill' });
    });

    it('shuffles from every song with the mood, not just the ones shown', async () => {
        mocks.getMoodTracks.mockResolvedValue(page([song('t1', 'Teardrop')], 500));
        const shuffled = [song('t9', 'Glory Box'), song('t7', 'Unfinished Sympathy')];
        mocks.getMoodShuffle.mockResolvedValue(shuffled);
        const { playArtistTrackList, toggleShuffle } = renderMood();

        fireEvent.click(await screen.findByRole('button', { name: 'Shuffle' }));

        await waitFor(() => expect(playArtistTrackList).toHaveBeenCalledWith(shuffled, 0, { type: 'Mood', id: 'chill' }));
        expect(mocks.getMoodShuffle).toHaveBeenCalledWith('chill', 100, undefined);
        expect(toggleShuffle).toHaveBeenCalledTimes(1);
    });

    it('shows more songs on request until every one is listed', async () => {
        mocks.getMoodTracks
            .mockResolvedValueOnce(page([song('t1', 'Teardrop')], 2))
            .mockResolvedValueOnce(page([song('t2', 'Roads')], 2));
        renderMood();

        fireEvent.click(await screen.findByRole('button', { name: 'Show more (1 left)' }));

        expect(await screen.findByText('Roads')).toBeInTheDocument();
        expect(mocks.getMoodTracks).toHaveBeenLastCalledWith('chill', 1, 100, undefined);
        expect(screen.queryByRole('button', { name: /Show more/ })).not.toBeInTheDocument();
    });

    it('does not load further pages on its own to find the song playing from this mood', async () => {
        mocks.getMoodTracks.mockResolvedValueOnce(page([song('t1', 'Teardrop')], 3));
        player.currentMedia = { id: 't3', playbackContextType: 'Music', musicSource: { type: 'Mood', id: 'chill' } };
        player.isPlaying = true;
        renderMood();

        await screen.findByText('Teardrop');
        await new Promise(done => setTimeout(done, 20));
        expect(mocks.getMoodTracks).toHaveBeenCalledTimes(1);
        expect(screen.getByRole('button', { name: /Show more/ })).toBeInTheDocument();
    });

    it('loads the next page when the end of the list comes into view', async () => {
        const watching = watchedElements();
        mocks.getMoodTracks
            .mockResolvedValueOnce(page([song('t1', 'Teardrop')], 2))
            .mockResolvedValueOnce(page([song('t2', 'Roads')], 2));
        renderMood();
        await screen.findByText('Teardrop');

        const end = screen.getByRole('button', { name: /Show more/ }).parentElement;
        act(() => { if (end) watching.get(end)?.([{ isIntersecting: true }]); });

        expect(await screen.findByText('Roads')).toBeInTheDocument();
        expect(mocks.getMoodTracks).toHaveBeenLastCalledWith('chill', 1, 100, undefined);
        vi.unstubAllGlobals();
    });

    it('keeps the title and the one play button in a slim bar once the header scrolls away', async () => {
        const watching = watchedElements();
        mocks.getMoodTracks.mockResolvedValueOnce(page([song('t1', 'Teardrop')]));
        const { playArtistTrackList } = renderMood();
        await screen.findByText('Teardrop');
        expect(document.querySelector('[data-music-list-bar]')).toBeNull();

        const header = screen.getByRole('heading', { name: 'Chill' }).closest('.border-b');
        act(() => { if (header) watching.get(header)?.([{ isIntersecting: false, boundingClientRect: { bottom: 40 }, rootBounds: { top: 64 } }]); });

        const bar = document.querySelector<HTMLElement>('[data-music-list-bar]');
        expect(bar).toHaveTextContent('Chill');
        fireEvent.click(within(bar as HTMLElement).getByRole('button', { name: /Play/ }));
        expect(playArtistTrackList).toHaveBeenCalledWith([expect.objectContaining({ id: 't1' })], 0, { type: 'Mood', id: 'chill' });

        act(() => { if (header) watching.get(header)?.([{ isIntersecting: true, boundingClientRect: { bottom: 300 }, rootBounds: { top: 64 } }]); });
        expect(document.querySelector('[data-music-list-bar]')).toBeNull();
        vi.unstubAllGlobals();
    });

    it('goes back when the server does not know the mood', async () => {
        mocks.getMoodTracks.mockResolvedValue(null);
        const { onMissing } = renderMood();

        await waitFor(() => expect(onMissing).toHaveBeenCalled());
    });
});

describe('BrowseByMoodRow', () => {
    it('opens a mood from its tile and shows how many songs it has', () => {
        const onOpen = vi.fn();
        render(<BrowseByMoodRow moods={[{ mood: 'chill', name: 'Chill', trackCount: 1234, sampleArtworkUrl: '/c.jpg' }]} onOpen={onOpen} />);

        expect(screen.getByText('1,234 songs')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: /Chill/ }));

        expect(onOpen).toHaveBeenCalledWith('chill');
    });

    it('is not shown when no song has been described yet', () => {
        const { container } = render(<BrowseByMoodRow moods={[]} onOpen={vi.fn()} />);

        expect(container).toBeEmptyDOMElement();
    });
});
