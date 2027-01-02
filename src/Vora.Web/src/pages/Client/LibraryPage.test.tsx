import { beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import LibraryPage from './LibraryPage';
import { DialogProvider } from '../../dialogs';
import type { LibraryItem, MediaLibrary } from '../../api/Media/libraryService';
import { StorageKeys } from '../../utils/storageKeys';

const mocks = vi.hoisted(() => ({
    getLibraryById: vi.fn(),
    getLibraryMedia: vi.fn(),
    getLibraryCollections: vi.fn(),
    getMyLibrarySort: vi.fn(),
    getPeople: vi.fn(),
}));

vi.mock('../../api/Media/videoPeopleService', () => ({ videoPeopleService: { getPeople: mocks.getPeople } }));

vi.mock('../../api/Users/profileService', () => ({
    profileService: { getMyLibrarySort: mocks.getMyLibrarySort },
}));

vi.mock('../../api/Media/libraryService', () => ({
    libraryService: { getLibraryById: mocks.getLibraryById, getLibraryMedia: mocks.getLibraryMedia },
}));

vi.mock('../../api/Collections/collectionService', () => ({
    collectionService: { getLibraryCollections: mocks.getLibraryCollections },
}));

vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));

const libraryId = 'lib-1';

const library = (type: string): MediaLibrary => ({
    id: libraryId,
    name: 'Family',
    type,
    folderPaths: [],
    scanner: '',
    findExtras: false,
    onlyShowTrailers: false,
    enableVideoPreviewThumbnails: false,
    enableCreditsDetection: false,
    enablePreviewDetection: false,
    episodeSorting: 0,
    episodeOrder: 0,
    useSeasonTitles: false,
    seasonsDisplay: 0,
    enableIntroDetection: false,
    minimumCollectionSize: 3,
    isBeingWatched: false,
    enableRealTimeWatching: false,
    metadataProviderId: 'local_metadata',
    localMetadataMode: 0,
    preferLocalArtwork: false,
});

const video = (id: string, title: string, releaseDate: string): LibraryItem => ({ id, title, releaseDate, type: 'Movie', libraryId });

const renderPage = () => render(
    <DialogProvider>
        <MemoryRouter initialEntries={[`/library/${libraryId}`]}>
            <Routes>
                <Route path="/library/:id" element={<LibraryPage />} />
            </Routes>
        </MemoryRouter>
    </DialogProvider>,
);

const shownTitles = (titles: string[]) => screen.getAllByText(new RegExp(`^(${titles.join('|')})$`)).map(node => node.textContent);

const videos = [
    video('1', 'Beach Day', '2019-07-04'),
    video('2', 'Wedding', '2021-06-12'),
    video('3', 'Birthday', '2020-03-01'),
];

beforeEach(() => {
    localStorage.clear();
    mocks.getPeople.mockResolvedValue([]);
    mocks.getLibraryMedia.mockResolvedValue(videos);
    mocks.getLibraryCollections.mockResolvedValue([]);
    mocks.getMyLibrarySort.mockResolvedValue({ sort: null, descending: false });
});

describe('LibraryPage sort', () => {
    it('opens an Other Videos library on its dates, newest first', async () => {
        mocks.getLibraryById.mockResolvedValue(library('HomeVideo'));

        renderPage();

        expect(await screen.findByRole('button', { name: /^Date/ })).toBeInTheDocument();
        expect(shownTitles(['Beach Day', 'Wedding', 'Birthday'])).toEqual(['Wedding', 'Birthday', 'Beach Day']);
    });

    it('keeps a sort the viewer already chose', async () => {
        localStorage.setItem(`vora_library_sort_${libraryId}`, 'title');
        localStorage.setItem(`vora_library_sortdir_${libraryId}`, 'asc');
        mocks.getLibraryById.mockResolvedValue(library('HomeVideo'));

        renderPage();

        expect(await screen.findByRole('button', { name: /^Title/ })).toBeInTheDocument();
        expect(shownTitles(['Beach Day', 'Wedding', 'Birthday'])).toEqual(['Beach Day', 'Birthday', 'Wedding']);
    });

    it('opens other libraries on their titles', async () => {
        mocks.getLibraryById.mockResolvedValue(library('Movie'));

        renderPage();

        const sort = await screen.findByRole('button', { name: /^Title/ });
        expect(within(sort).queryByText('Date')).toBeNull();
    });

    it('opens on the sort chosen for the profile in Settings', async () => {
        mocks.getMyLibrarySort.mockResolvedValue({ sort: 'ReleaseDate', descending: true });
        mocks.getLibraryById.mockResolvedValue(library('Movie'));

        renderPage();

        expect(await screen.findByRole('button', { name: /^Release Date/ })).toBeInTheDocument();
        expect(shownTitles(['Beach Day', 'Wedding', 'Birthday'])).toEqual(['Wedding', 'Birthday', 'Beach Day']);
    });

    it('remembers a sort picked on the page until the profile sort changes', async () => {
        mocks.getLibraryById.mockResolvedValue(library('Movie'));
        const first = renderPage();

        fireEvent.click(await screen.findByRole('button', { name: /^Title/ }));
        fireEvent.click(screen.getByRole('button', { name: /^Release Date/ }));
        first.unmount();

        renderPage();
        expect(await screen.findByRole('button', { name: /^Release Date/ })).toBeInTheDocument();
        cleanup();

        mocks.getMyLibrarySort.mockResolvedValue({ sort: 'DateAdded', descending: true });
        renderPage();
        expect(await screen.findByRole('button', { name: /^Date Added/ })).toBeInTheDocument();
    });

    it('opens on the server default when the profile sort cannot be read', async () => {
        mocks.getMyLibrarySort.mockRejectedValue(new Error('offline'));
        mocks.getLibraryById.mockResolvedValue(library('HomeVideo'));

        renderPage();

        expect(await screen.findByRole('button', { name: /^Date/ })).toBeInTheDocument();
    });
});

describe('LibraryPage posters', () => {
    it('gives an admin no delete button on a poster, since the poster menu has Delete', async () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        mocks.getLibraryById.mockResolvedValue(library('Movie'));

        renderPage();

        expect(await screen.findByText('Wedding')).toBeInTheDocument();
        expect(screen.queryByTitle('Delete')).toBeNull();
        expect(screen.queryByRole('button', { name: /^Delete / })).toBeNull();
    });
});

describe('LibraryPage network filter', () => {
    const show = (id: string, title: string, networks: string[]): LibraryItem => ({ id, title, type: 'TvShow', libraryId, releaseDate: '2020-01-01', networks });

    it('shows only the titles from the network picked', async () => {
        mocks.getLibraryById.mockResolvedValue(library('TvShow'));
        mocks.getLibraryMedia.mockResolvedValue([
            show('1', 'The Sopranos', ['HBO']),
            show('2', 'Severance', ['Apple TV+']),
            show('3', 'Succession', ['HBO', 'Max']),
        ]);

        renderPage();
        expect(await screen.findByText('Severance')).toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: /^All/ }));
        fireEvent.click(screen.getByRole('button', { name: 'Network' }));
        expect(screen.getByRole('button', { name: 'Apple TV+' })).toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'HBO' }));

        expect(shownTitles(['The Sopranos', 'Severance', 'Succession'])).toEqual(['Succession', 'The Sopranos']);
    });

    it('offers no network filter where no title has a network', async () => {
        mocks.getLibraryById.mockResolvedValue(library('Movie'));

        renderPage();
        expect(await screen.findByText('Wedding')).toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: /^All/ }));
        expect(screen.queryByRole('button', { name: 'Network' })).toBeNull();
    });
});

describe('people in an Other Videos library', () => {
    beforeEach(() => {
        mocks.getLibraryById.mockResolvedValue(library('HomeVideo'));
        mocks.getLibraryMedia.mockResolvedValue([{ ...videos[0], personIds: ['a'] }, { ...videos[1], personIds: ['a', 'b'] }, videos[2]]);
        mocks.getPeople.mockResolvedValue([{ id: 'a', name: 'Ada Salt', videoCount: 2 }, { id: 'b', name: 'Ben Reed', videoCount: 1 }]);
    });

    it('filters by people who are in a video together', async () => {
        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'All' }));
        fireEvent.click(screen.getByRole('button', { name: 'People' }));
        fireEvent.click(screen.getByRole('checkbox', { name: 'Ada Salt' }));
        expect(screen.getByText('2 items')).toBeInTheDocument();
        fireEvent.click(screen.getByRole('checkbox', { name: 'Ben Reed' }));

        expect(screen.getByText('1 item')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Ada Salt + Ben Reed' })).toBeInTheDocument();
    });

    it('shows the people with how many videos they are in', async () => {
        renderPage();
        fireEvent.click(await screen.findByRole('tab', { name: 'People' }));

        expect(screen.getByRole('button', { name: /Ada Salt/ })).toHaveTextContent('2 videos');
    });

    it('lets an admin pick many videos', async () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'true');
        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Select' }));
        fireEvent.click(screen.getByRole('button', { name: /Beach Day/ }));

        expect(screen.getByText('1 selected')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Remove people…' })).toBeEnabled();
        fireEvent.click(screen.getByRole('button', { name: 'Done' }));
        expect(screen.getByRole('button', { name: 'Select' })).toBeInTheDocument();
    });
});
