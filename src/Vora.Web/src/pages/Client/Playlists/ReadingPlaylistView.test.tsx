import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { BookListItem } from '../../../api/Books/bookService';
import type { PlaylistDetailsVM, PlaylistItemVM } from '../../../api/Collections/playlistService';
import { AddToPlaylistContext } from '../../../components/Collections/addToPlaylist';
import { madeUpIssue } from '../../../components/Comics/madeUpComics';
import type { ReadingPlaylistType } from '../../../utils/playlistTypes';
import ReadingPlaylistView from './ReadingPlaylistView';

const player = vi.hoisted(() => ({ playQueue: vi.fn(), playMedia: vi.fn() }));
vi.mock('../../../contexts/usePlayer', () => ({
    usePlayer: () => ({ ...player, currentMedia: null, isPlaying: false, seek: vi.fn(), togglePlay: vi.fn(), setMinimized: vi.fn() }),
}));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ alert: vi.fn(), confirm: vi.fn(), prompt: vi.fn() }) }));
vi.mock('../../../hooks/useFavorites', () => ({ useFavorites: () => ({ menuFor: () => [], isFavorite: () => false, toggle: vi.fn() }) }));
vi.mock('../../../components/Books/useWantedBook', () => ({ useWantedBook: () => ({ isWanted: false, toggle: vi.fn() }) }));

const book = (id: string, title: string, change: Partial<BookListItem> = {}): BookListItem => ({
    id, libraryId: 'lib', format: 'Audiobook', title, authors: 'Ann Author', narrators: '', lengthSeconds: 7200, positionSeconds: 0, progress: 0, isFinished: false, ...change,
} as BookListItem);

const item = (id: string, mediaItemId: string, parts: Partial<PlaylistItemVM>): PlaylistItemVM =>
    ({ id, mediaItemId, title: '', order: 0, isPlayed: false, resumePositionSeconds: 0, ...parts } as PlaylistItemVM);

const playlist = (type: ReadingPlaylistType, items: PlaylistItemVM[]): PlaylistDetailsVM =>
    ({ id: 'pl', name: 'In order', mediaType: type, items, posterUrls: [], backdropUrls: [], isOwner: true, isShared: false, ownerName: 'Sam' } as unknown as PlaylistDetailsVM);

const actions = { onChanged: vi.fn(), onStartOver: vi.fn(), onRemove: vi.fn() };
const addToPlaylist = vi.fn();
const Address = () => { const { pathname, search } = useLocation(); return <p>{pathname + search}</p>; };

const show = (type: ReadingPlaylistType, items: PlaylistItemVM[], canEdit = true) => render(
    <AddToPlaylistContext.Provider value={addToPlaylist}>
        <MemoryRouter initialEntries={['/playlist/pl']}>
            <Routes>
                <Route path="/playlist/:id" element={(
                    <ReadingPlaylistView
                        playlist={playlist(type, items)}
                        type={type}
                        canEdit={canEdit}
                        headerActions={null}
                        {...actions}
                        draggedIndex={null}
                        onDragStart={vi.fn()}
                        onDragOver={vi.fn()}
                        onDrop={vi.fn()}
                        touchReorder={{ drag: null, handleProps: () => ({}), rowStyle: () => undefined } as never}
                    />
                )} />
                <Route path="*" element={<Address />} />
            </Routes>
        </MemoryRouter>
    </AddToPlaylistContext.Provider>,
);

beforeEach(() => { vi.clearAllMocks(); });

describe('a playlist of audiobooks', () => {
    const items = [
        item('a', 'b1', { book: book('b1', 'First', { isFinished: true, progress: 1 }) }),
        item('b', 'b2', { book: book('b2', 'Second', { positionSeconds: 3600, progress: 0.5 }) }),
        item('c', 'b3', { book: book('b3', 'Third') }),
    ];

    it('continues at the first unfinished book and queues what follows', () => {
        show('Audiobooks', items);

        fireEvent.click(screen.getByRole('button', { name: 'Continue' }));

        expect(player.playQueue.mock.calls[0][0].map((media: { id: string }) => media.id)).toEqual(['b2', 'b3']);
    });

    it('shows each place and what is finished', () => {
        show('Audiobooks', items);

        const rows = screen.getAllByRole('listitem');
        expect(within(rows[0]).getByRole('img', { name: 'Finished' })).toBeInTheDocument();
        expect(within(rows[1]).getByText(/left$/)).toBeInTheDocument();
        expect(screen.getByText(/3 audiobooks.*1 finished/)).toBeInTheDocument();
    });

    it('marks a book whose cover is hidden', () => {
        const { container } = show('Books', [item('i1', 'b1', { book: book('b1', 'Later', { format: 'EBook', hidesSpoilers: true }) }), item('i2', 'b2', { book: book('b2', 'Plain', { format: 'EBook' }) })]);
        expect(container.querySelectorAll('path[d^="M9.9 4.24"]')).toHaveLength(1);
    });

    it('offers the book menu on right-click, with Add to playlist', () => {
        show('Audiobooks', items);

        fireEvent.contextMenu(screen.getAllByRole('listitem')[2]);
        fireEvent.click(screen.getByRole('menuitem', { name: 'Add to playlist…' }));

        expect(addToPlaylist).toHaveBeenCalledWith({ id: 'b3', kind: 'audiobooks', serverId: undefined });
    });
});

describe('a playlist to read', () => {
    it('opens the next book with the playlist it came from', () => {
        show('Books', [item('a', 'b1', { book: book('b1', 'First', { format: 'EBook' }) })]);

        fireEvent.click(screen.getByRole('button', { name: 'Start' }));

        expect(screen.getByText('/read/b1?playlist=pl')).toBeInTheDocument();
    });

    it('opens a comic with the playlist, and leaves the editing to the owner', () => {
        show('Comics', [item('a', 'i1', { comicIssue: madeUpIssue(1) })], false);
        expect(screen.queryByRole('button', { name: /^Remove/ })).toBeNull();

        fireEvent.click(screen.getByRole('button', { name: 'Start' }));

        expect(screen.getByText('/read-comic/i1?playlist=pl')).toBeInTheDocument();
    });

    it('takes a title out without opening it', () => {
        show('Comics', [item('a', 'i1', { comicIssue: madeUpIssue(1) })]);

        fireEvent.click(screen.getByRole('button', { name: /^Remove/ }));

        expect(actions.onRemove).toHaveBeenCalledWith('a');
        expect(screen.getByRole('heading', { name: 'In order' })).toBeInTheDocument();
    });
});
