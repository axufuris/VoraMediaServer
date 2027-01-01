import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import ReadingImportPanel from './ReadingImportPanel';
import type { ReadingImport } from '../../api/Books/readingImportService';

const mocks = vi.hoisted(() => ({ getLibraries: vi.fn(), preview: vi.fn(), save: vi.fn() }));

vi.mock('../../api/Media/libraryService', () => ({ libraryService: { getLibraries: mocks.getLibraries } }));
vi.mock('../../api/Books/readingImportService', () => ({ readingImportService: { preview: mocks.preview, save: mocks.save } }));

const result = (changes: Partial<ReadingImport> = {}): ReadingImport => ({
    source: 'Goodreads', isSaved: false, books: 3, comics: 0, placesAdded: 0, inLibrary: 2, notInLibrary: 1, newlyRead: 2, alreadyRead: 0, datesAdded: 1, started: 0,
    ratingsAdded: 0, ratingsKept: 1, wantToRead: 0, wantToReadAdded: 0, missing: [{ title: 'Stone', author: 'Bo Sample', shelf: 'Read' }], ...changes,
});

const file = new File(['Title'], 'export.csv', { type: 'text/csv' });
const pick = async () => fireEvent.change(await screen.findByLabelText('Goodreads, StoryGraph or Calibre export'), { target: { files: [file] } });

describe('ReadingImportPanel', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(mock => mock.mockReset());
        mocks.getLibraries.mockResolvedValue([{ id: 'l1', name: 'Audiobooks', type: 'Audiobook' }]);
        mocks.preview.mockResolvedValue(result());
        mocks.save.mockResolvedValue(result({ isSaved: true }));
    });

    it('stays away from a server without books', async () => {
        mocks.getLibraries.mockResolvedValue([{ id: 'l1', name: 'Movies', type: 'Movie' }]);
        const { container } = render(<ReadingImportPanel />);

        await waitFor(() => expect(mocks.getLibraries).toHaveBeenCalled());
        expect(container).toBeEmptyDOMElement();
    });

    it('shows what the file changes before saving it', async () => {
        render(<ReadingImportPanel serverId="s1" />);
        await pick();

        expect(await screen.findByText('2 books will be marked as read.')).toBeInTheDocument();
        expect(screen.getByText('Stone · Bo Sample · read')).toBeInTheDocument();
        expect(mocks.save).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: 'Import' }));

        expect(await screen.findByText('Import complete.')).toBeInTheDocument();
        expect(screen.getByText('2 books marked as read.')).toBeInTheDocument();
        expect(mocks.save).toHaveBeenCalledWith(file, false, 's1');
        expect(screen.queryByRole('button', { name: 'Import' })).not.toBeInTheDocument();
    });

    it('asks again what replacing the ratings changes', async () => {
        render(<ReadingImportPanel />);
        await pick();
        fireEvent.click(await screen.findByRole('switch', { name: 'Replace my ratings' }));

        await waitFor(() => expect(mocks.preview).toHaveBeenLastCalledWith(file, true, undefined));
    });

    it('offers no import when everything is there already', async () => {
        mocks.preview.mockResolvedValue(result({ newlyRead: 0, datesAdded: 0, alreadyRead: 2 }));
        render(<ReadingImportPanel />);
        await pick();

        expect(await screen.findByText('There is nothing new to import.')).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Import' })).not.toBeInTheDocument();
    });

    it('says why a file was refused', async () => {
        mocks.preview.mockRejectedValue(new Error('This isn’t a Goodreads, StoryGraph or Calibre export.'));
        render(<ReadingImportPanel />);
        await pick();

        expect(await screen.findByRole('alert')).toHaveTextContent('This isn’t a Goodreads, StoryGraph or Calibre export.');
    });
});
