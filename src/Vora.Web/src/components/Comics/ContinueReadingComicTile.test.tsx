import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, useParams } from 'react-router-dom';
import { beforeEach, expect, it, vi } from 'vitest';
import { DialogProvider } from '../../dialogs';
import ContinueReadingComicTile from './ContinueReadingComicTile';
import { madeUpIssue } from './madeUpComics';

const mocks = vi.hoisted(() => ({ hideFromContinueReading: vi.fn() }));
vi.mock('../../api/Comics/comicService', () => ({ comicService: mocks }));

const Reader = () => {
    const { serverId, id } = useParams();
    return <p>Reading {id} on {serverId}</p>;
};
const onChanged = vi.fn();
const show = (kind: 'Continue' | 'Next') => render(
    <DialogProvider>
        <MemoryRouter initialEntries={['/']}>
            <Routes>
                <Route path="/" element={<ContinueReadingComicTile serverId="s1" onChanged={onChanged} comic={{ kind, lastReadAt: '', issue: madeUpIssue(12, kind === 'Continue' ? { pageIndex: 8, progress: 0.4 } : {}) }} />} />
                <Route path="/server/:serverId/read-comic/:id" element={<Reader />} />
            </Routes>
        </MemoryRouter>
    </DialogProvider>,
);

beforeEach(() => {
    vi.clearAllMocks();
    mocks.hideFromContinueReading.mockResolvedValue({ issueId: 'i12' });
});

it('opens the reader straight away, on the server the comic is on', () => {
    show('Continue');
    expect(screen.getByText('Page 9 of 22')).toBeInTheDocument();

    fireEvent.click(screen.getByText('Harbor Watch'));

    expect(screen.getByText('Reading i12 on s1')).toBeInTheDocument();
});

it('has nothing to start over on the next issue', async () => {
    show('Next');
    fireEvent.contextMenu(screen.getByText('Next issue'));

    expect(await screen.findByRole('menuitem', { name: 'Go to series' })).toBeInTheDocument();
    expect(screen.queryByRole('menuitem', { name: 'Start over' })).toBeNull();
    fireEvent.click(screen.getByRole('menuitem', { name: 'Remove from Continue Reading' }));
    expect(mocks.hideFromContinueReading).toHaveBeenCalledWith('i12', 's1');
    await waitFor(() => expect(onChanged).toHaveBeenCalled());
});
