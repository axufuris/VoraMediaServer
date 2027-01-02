import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { ComicTextCoverageVM } from '../../../api/Media/libraryAdminService';
import ComicTextCard from './ComicTextCard';

const mocks = vi.hoisted(() => ({ getComicTextCoverage: vi.fn(), readComicText: vi.fn(), alert: vi.fn() }));

vi.mock('../../../api/Media/libraryAdminService', () => ({ libraryAdminService: mocks }));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ alert: mocks.alert }) }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));

const coverage = (changes: Partial<ComicTextCoverageVM> = {}): ComicTextCoverageVM => ({
    total: 200, ready: 50, couldNotBeRead: 3, isRunning: false, isWaiting: false, hasFiles: true, ...changes,
});

const show = async (answer: ComicTextCoverageVM) => {
    mocks.getComicTextCoverage.mockResolvedValue(answer);
    render(<MemoryRouter><ComicTextCard libraryId="lib1" /></MemoryRouter>);
    await waitFor(() => expect(mocks.getComicTextCoverage).toHaveBeenCalled());
};

describe('ComicTextCard', () => {
    beforeEach(() => Object.values(mocks).forEach(mock => mock.mockReset()));

    it('counts the comics whose text was read, those left and those that failed', async () => {
        await show(coverage());

        expect(await screen.findByText('50 (25%)')).toBeInTheDocument();
        expect(screen.getByText('147')).toBeInTheDocument();
        expect(screen.getByText('3')).toBeInTheDocument();
    });

    it('reads the library when asked and shows that it is under way', async () => {
        await show(coverage());
        const button = await screen.findByRole('button', { name: 'Read now' });
        await waitFor(() => expect(button).toBeEnabled());
        mocks.readComicText.mockResolvedValue(undefined);
        mocks.getComicTextCoverage.mockResolvedValue(coverage({ isRunning: true }));

        fireEvent.click(button);

        expect(await screen.findByRole('button', { name: 'Reading…' })).toBeDisabled();
        expect(mocks.readComicText).toHaveBeenCalledWith('lib1', undefined);
    });

    it('points to the Read-Along page while the files are missing', async () => {
        await show(coverage({ hasFiles: false }));

        expect(await screen.findByRole('link', { name: 'Download them on the Read-Along page' })).toHaveAttribute('href', '/admin/read-along');
        expect(screen.getByRole('button', { name: 'Read now' })).toBeDisabled();
    });

    it('has nothing to start once every comic is read', async () => {
        await show(coverage({ ready: 200, couldNotBeRead: 0 }));

        expect(await screen.findByText('200 (100%)')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Read now' })).toBeDisabled();
    });
});
