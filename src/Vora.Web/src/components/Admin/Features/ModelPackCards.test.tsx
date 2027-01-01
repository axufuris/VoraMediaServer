import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { ModelPack } from '../../../api/Books/modelPackService';
import { DialogProvider } from '../../../dialogs';
import ModelPackCards from './ModelPackCards';

const mocks = vi.hoisted(() => ({ list: vi.fn(), download: vi.fn(), remove: vi.fn() }));
vi.mock('../../../api/Books/modelPackService', () => ({ modelPackService: mocks }));

const pack = (changes: Partial<ModelPack> = {}): ModelPack => ({
    id: 'voices', sizeBytes: 330_000_000, folder: '/app/data/models/voices', isReady: false, hasFiles: false,
    files: [{ fileName: 'speaker.onnx', sizeBytes: 325_000_000, sha256: 'abc', address: 'https://example.com/model.onnx' }], ...changes,
});

const open = () => render(<DialogProvider><ModelPackCards /></DialogProvider>);

describe('ModelPackCards', () => {
    beforeEach(() => Object.values(mocks).forEach(mock => mock.mockReset().mockResolvedValue(undefined)));

    it('downloads a pack and shows how far it is', async () => {
        mocks.list.mockResolvedValueOnce([pack()]).mockResolvedValue([pack({ progress: 0.426, hasFiles: true })]);
        open();
        fireEvent.click(await screen.findByRole('button', { name: "Download Vora's voices" }));
        expect(await screen.findByRole('progressbar')).toHaveAttribute('aria-valuenow', '42');
        expect(mocks.download).toHaveBeenCalledWith('voices', undefined);
        expect(screen.queryByRole('button')).not.toBeInTheDocument();
    });

    it('asks before it removes the files', async () => {
        mocks.list.mockResolvedValue([pack({ isReady: true, hasFiles: true })]);
        open();
        fireEvent.click(await screen.findByRole('button', { name: "Remove Vora's voices" }));
        expect(mocks.remove).not.toHaveBeenCalled();
        fireEvent.click(await screen.findByRole('button', { name: 'Remove' }));
        await waitFor(() => expect(mocks.remove).toHaveBeenCalledWith('voices', undefined));
    });

    it('says why a download failed and offers it again', async () => {
        mocks.list.mockResolvedValue([pack({ error: "Vora couldn't get speaker.onnx.", hasFiles: true })]);
        open();
        expect(await screen.findByText("Vora couldn't get speaker.onnx.")).toBeInTheDocument();
        expect(screen.getByRole('button', { name: "Download Vora's voices" })).toBeEnabled();
        expect(screen.getByRole('link', { name: 'speaker.onnx' })).toHaveAttribute('href', 'https://example.com/model.onnx');
    });
});
