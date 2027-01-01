import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { ReadAlongOverview } from '../../../api/Books/readAlongService';
import { DialogProvider } from '../../../dialogs';
import ReadAlongPage from './ReadAlongPage';

const mocks = vi.hoisted(() => ({ getOverview: vi.fn(), saveSettings: vi.fn(), removeModel: vi.fn(), make: vi.fn(), retryFailed: vi.fn() }));
vi.mock('../../../api/Books/readAlongService', () => ({ readAlongService: mocks }));
vi.mock('../../../components/Admin/Features/ModelPackCards', () => ({ default: () => null }));

const overview = (changes: Partial<ReadAlongOverview> = {}): ReadAlongOverview => ({
    isOn: false, canListen: true, model: 'base', modelsFolder: '/app/data/models',
    models: [
        { id: 'base', fileName: 'ggml-base.bin', sizeBytes: 148_000_000, sha256: 'abc', address: 'https://example.com/ggml-base.bin', isDownloaded: true },
        { id: 'small', fileName: 'ggml-small.bin', sizeBytes: 488_000_000, sha256: 'def', address: 'https://example.com/ggml-small.bin', isDownloaded: false },
    ],
    books: 3, ready: 1, waiting: 0, failed: 1, problems: [], ...changes,
});

const open = () => render(<MemoryRouter><DialogProvider><ReadAlongPage /></DialogProvider></MemoryRouter>);

describe('ReadAlongPage', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(mock => mock.mockReset().mockResolvedValue(undefined));
        mocks.getOverview.mockResolvedValue(overview());
        mocks.saveSettings.mockImplementation((isOn: boolean, model: string) => Promise.resolve(overview({ isOn, model })));
    });

    it('turns on and changes the model', async () => {
        open();
        fireEvent.click(await screen.findByRole('switch'));
        await waitFor(() => expect(mocks.saveSettings).toHaveBeenCalledWith(true, 'base', undefined));
        await waitFor(() => expect(screen.getByLabelText('Speech model')).toBeEnabled());
        fireEvent.change(screen.getByLabelText('Speech model'), { target: { value: 'small' } });
        await waitFor(() => expect(mocks.saveSettings).toHaveBeenCalledWith(true, 'small', undefined));
    });

    it('asks before it removes a downloaded model', async () => {
        open();
        fireEvent.click(await screen.findByRole('button', { name: 'Remove the Standard model' }));
        expect(mocks.removeModel).not.toHaveBeenCalled();
        fireEvent.click(await screen.findByRole('button', { name: 'Remove' }));
        await waitFor(() => expect(mocks.removeModel).toHaveBeenCalledWith('base', undefined));
    });

    it('lists the books with a problem', async () => {
        mocks.getOverview.mockResolvedValue(overview({
            isOn: true,
            canListen: false,
            problems: [
                { ebookId: 'e1', audiobookId: 'a1', title: 'Tides', status: 'Failed', error: 'The audio could not be read.' },
                { ebookId: 'e2', audiobookId: 'a2', title: 'Dunes', status: 'Ready', coverage: 0.5 },
            ],
        }));
        open();
        expect(await screen.findByText('The audio could not be read.')).toBeInTheDocument();
        expect(screen.getByText(/covers 50% of this book/)).toBeInTheDocument();
        expect(screen.getByText(/whisper.cpp isn't installed/)).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Try Dunes again' })).not.toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'View log of Tides' })).toHaveAttribute('href', '/admin/tasks/logs?itemId=e1&item=Tides');
        expect(screen.queryByRole('link', { name: 'View log of Dunes' })).not.toBeInTheDocument();
        fireEvent.click(screen.getByRole('button', { name: 'Try Tides again' }));
        await waitFor(() => expect(mocks.make).toHaveBeenCalledWith('e1', 'a1', undefined));
    });
});
