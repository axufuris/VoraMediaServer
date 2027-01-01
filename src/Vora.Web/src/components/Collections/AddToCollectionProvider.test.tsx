import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { BookListItem } from '../../api/Books/bookService';
import { DialogProvider } from '../../dialogs';
import { StorageKeys } from '../../utils/storageKeys';
import BookTile from '../Books/BookTile';
import AddToCollectionProvider from './AddToCollectionProvider';

const mocks = vi.hoisted(() => ({
    getCollectionsHolding: vi.fn(),
    addToCollection: vi.fn(),
    getLibraryCollections: vi.fn(),
    getGlobalCollections: vi.fn(),
}));

vi.mock('../../api/Collections/collectionAdminService', () => ({
    collectionAdminService: { getCollectionsHolding: mocks.getCollectionsHolding, addToCollection: mocks.addToCollection },
}));
vi.mock('../../api/Collections/collectionService', () => ({
    collectionService: { getLibraryCollections: mocks.getLibraryCollections, getGlobalCollections: mocks.getGlobalCollections },
}));
vi.mock('../../hooks/useFavorites', () => ({ useFavorites: () => ({ favorites: null, menuFor: () => [] }) }));
vi.mock('../../contexts/usePlayer', () => ({
    usePlayer: () => ({ currentMedia: null, isPlaying: false, playMedia: vi.fn(), seek: vi.fn(), setMinimized: vi.fn(), togglePlayPause: vi.fn() }),
}));

const book: BookListItem = {
    id: 'b-1', title: 'Night Train', libraryId: 'lib-1', format: 'EBook', authors: 'Ada Writer', lengthSeconds: 0, editions: 1,
    positionSeconds: 0, progress: 0, isFinished: false, addedAt: '2026-12-01T00:00:00Z',
};
const collection = (id: string, title: string) => ({ id, title, itemCount: 1, systemGenerated: false });

const openMenu = () => {
    render(
        <DialogProvider>
            <MemoryRouter>
                <AddToCollectionProvider><BookTile book={book} serverId="srv" onChanged={vi.fn()} /></AddToCollectionProvider>
            </MemoryRouter>
        </DialogProvider>,
    );
    fireEvent.contextMenu(screen.getByText('Night Train'));
};

beforeEach(() => {
    vi.clearAllMocks();
    localStorage.setItem(StorageKeys.isServerAdmin, 'true');
    mocks.getCollectionsHolding.mockResolvedValue(['c-1']);
    mocks.addToCollection.mockResolvedValue(undefined);
    mocks.getLibraryCollections.mockResolvedValue([collection('c-1', 'Trains')]);
    mocks.getGlobalCollections.mockResolvedValue([collection('c-1', 'Trains'), collection('c-2', 'Halloween')]);
});

describe('AddToCollectionProvider', () => {
    it("puts a book in one of its library's or the global collections, marking those that hold it", async () => {
        openMenu();
        fireEvent.click(screen.getByText('Add to collection…'));

        expect(await screen.findByRole('checkbox', { name: /Trains/ })).toBeChecked();
        const halloween = screen.getByRole('checkbox', { name: /Halloween/ });
        expect(halloween).not.toBeChecked();
        expect(screen.getAllByRole('checkbox')).toHaveLength(2);
        fireEvent.click(halloween);

        await waitFor(() => expect(mocks.addToCollection).toHaveBeenCalledWith('c-2', 'b-1', 'srv'));
        expect(mocks.getCollectionsHolding).toHaveBeenCalledWith('b-1', 'srv');
    });

    it('offers it to admins only', () => {
        localStorage.setItem(StorageKeys.isServerAdmin, 'false');
        openMenu();

        expect(screen.getByText('Go to book')).toBeInTheDocument();
        expect(screen.queryByText('Add to collection…')).toBeNull();
    });
});
