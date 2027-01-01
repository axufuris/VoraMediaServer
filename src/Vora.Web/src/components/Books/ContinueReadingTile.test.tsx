import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useParams } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { DialogProvider } from '../../dialogs';
import ContinueReadingTile from './ContinueReadingTile';

const mocks = vi.hoisted(() => ({ hideFromContinueListening: vi.fn() }));

vi.mock('../../api/Books/bookService', () => ({ bookService: mocks }));
vi.mock('../../contexts/usePlayer', () => ({
    usePlayer: () => ({ currentMedia: null, isPlaying: false, playMedia: vi.fn(), seek: vi.fn(), setMinimized: vi.fn(), togglePlayPause: vi.fn() }),
}));

const Reader = () => {
    const { serverId, id } = useParams();
    return <p>Reading {id} on {serverId}</p>;
};

const onChanged = vi.fn();
const show = () => render(
    <DialogProvider>
        <MemoryRouter initialEntries={['/']}>
            <Routes>
                <Route path="/" element={<ContinueReadingTile serverId="s1" onChanged={onChanged} book={{ id: 'b1', title: 'Paper Boats', authors: 'Ada Writer', progress: 0.42, lastReadAt: '2026-12-31T10:00:00Z' }} />} />
                <Route path="/server/:serverId/read/:id" element={<Reader />} />
            </Routes>
        </MemoryRouter>
    </DialogProvider>,
);

beforeEach(() => {
    vi.clearAllMocks();
    mocks.hideFromContinueListening.mockResolvedValue({ bookId: 'b1' });
});

describe('ContinueReadingTile', () => {
    it('opens the reader straight away, on the server the book is on', () => {
        show();
        expect(screen.getByText('42% read')).toBeInTheDocument();

        fireEvent.click(screen.getByText('Paper Boats'));

        expect(screen.getByText('Reading b1 on s1')).toBeInTheDocument();
    });

    it('takes a book off the row and loads the row again', async () => {
        show();

        fireEvent.click(screen.getByTitle('Remove from Continue Reading'));

        expect(mocks.hideFromContinueListening).toHaveBeenCalledWith('b1', 's1');
        await waitFor(() => expect(onChanged).toHaveBeenCalled());
    });
});
