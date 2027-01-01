import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import ReadingServerImportPanel from './ReadingServerImportPanel';
import type { ReadingImport } from '../../api/Books/readingImportService';

const mocks = vi.hoisted(() => ({ getServers: vi.fn(), previewServer: vi.fn(), saveServer: vi.fn() }));
vi.mock('../../api/Books/readingImportService', () => ({ readingImportService: mocks }));

const komga = { id: 'komga_history', name: 'Komga', whereToFindTheKey: 'In Komga, open My account.' };
const kavita = { id: 'kavita_history', name: 'Kavita', whereToFindTheKey: 'In Kavita, open your settings.' };

const result = (changes: Partial<ReadingImport> = {}): ReadingImport => ({
    serverName: 'Komga', isSaved: false, books: 4, comics: 4, inLibrary: 3, notInLibrary: 1, newlyRead: 1, alreadyRead: 0, datesAdded: 1, started: 2, placesAdded: 1,
    ratingsAdded: 0, ratingsKept: 0, wantToRead: 0, wantToReadAdded: 0, missing: [{ title: 'Tin Garden #12', shelf: 'Reading' }], ...changes,
});

const check = async () => {
    fireEvent.change(await screen.findByLabelText('Your Komga key'), { target: { value: ' made-up ' } });
    fireEvent.click(screen.getByRole('button', { name: 'Check' }));
};

describe('ReadingServerImportPanel', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(mock => mock.mockReset());
        mocks.getServers.mockResolvedValue([komga]);
        mocks.previewServer.mockResolvedValue(result());
        mocks.saveServer.mockResolvedValue(result({ isSaved: true }));
    });

    it('stays away when no server was set up', async () => {
        mocks.getServers.mockResolvedValue([]);
        const { container } = render(<ReadingServerImportPanel />);

        await waitFor(() => expect(mocks.getServers).toHaveBeenCalled());
        expect(container).toBeEmptyDOMElement();
    });

    it('shows what changes, then imports it and forgets the key', async () => {
        render(<ReadingServerImportPanel serverId="s1" />);
        await check();

        expect(await screen.findByText('3 of the 4 comics you started on Komga are in your library.')).toBeInTheDocument();
        expect(screen.getByText('2 comics you are in will be added to your Continue rows, 1 of them where you left off.')).toBeInTheDocument();
        expect(mocks.previewServer).toHaveBeenCalledWith('komga_history', { key: 'made-up', replaceRatings: false, readAgain: true }, 's1');

        fireEvent.click(screen.getByRole('button', { name: 'Import' }));

        expect(await screen.findByText('Import complete.')).toBeInTheDocument();
        expect(mocks.saveServer).toHaveBeenCalledWith('komga_history', { key: 'made-up', replaceRatings: false }, 's1');
        expect(screen.getByLabelText('Your Komga key')).toHaveValue('');
        expect(screen.queryByRole('button', { name: 'Import' })).not.toBeInTheDocument();
    });

    it('does not read the server twice to see what replacing the ratings changes', async () => {
        render(<ReadingServerImportPanel />);
        await check();
        fireEvent.click(await screen.findByRole('switch', { name: 'Replace my ratings' }));

        await waitFor(() => expect(mocks.previewServer).toHaveBeenLastCalledWith('komga_history', { key: 'made-up', replaceRatings: true, readAgain: false }, undefined));
    });

    it('asks for the key of the server that was picked', async () => {
        mocks.getServers.mockResolvedValue([kavita, komga]);
        render(<ReadingServerImportPanel />);
        fireEvent.change(await screen.findByLabelText('Your Kavita key'), { target: { value: 'made-up' } });
        fireEvent.click(screen.getByRole('button', { name: 'Komga' }));

        expect(screen.getByLabelText('Your Komga key')).toHaveValue('');
        expect(screen.getByText(/In Komga, open My account\./)).toBeInTheDocument();
    });

    it('says why the server refused', async () => {
        mocks.previewServer.mockRejectedValue(new Error('Komga refused the key.'));
        render(<ReadingServerImportPanel />);
        await check();

        expect(await screen.findByRole('alert')).toHaveTextContent('Komga refused the key.');
    });
});
