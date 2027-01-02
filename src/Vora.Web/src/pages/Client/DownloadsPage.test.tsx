import { act, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { DialogProvider } from '../../dialogs';
import { closeDownloads, openDownloads } from '../../offline/downloadManager';
import { allowAccess, bookInfo, fakeDownloads, OTHER, PROFILE, savedDownload, type FakeDownloads } from '../../test/fakeDownloads';
import DownloadsPage from './DownloadsPage';

const playMedia = vi.hoisted(() => vi.fn());
vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => ({ playMedia }) }));

const show = async (fill: (fake: FakeDownloads) => void) => {
    const fake = fakeDownloads();
    allowAccess(fake);
    fill(fake);
    render(<MemoryRouter><DialogProvider><DownloadsPage /></DialogProvider></MemoryRouter>);
    await act(() => openDownloads(PROFILE));
    return fake;
};

describe('DownloadsPage', () => {
    afterEach(() => {
        act(() => closeDownloads());
        delete window.voraDesktop;
    });

    it('says how to begin when there is nothing', async () => {
        await show(() => undefined);

        expect(screen.getByText('Nothing downloaded yet')).toBeTruthy();
    });

    it('lists what is on the way apart from what is here, and pauses it', async () => {
        const fake = await show(each => {
            each.put(savedDownload(bookInfo()));
            each.put(savedDownload(bookInfo({ id: OTHER, title: 'Salt Road' }), { state: 'saving', savedBytes: 500 }));
        });

        expect(screen.getByText('Downloading')).toBeTruthy();
        expect(screen.getByText('On this device')).toBeTruthy();
        fireEvent.click(screen.getByRole('button', { name: 'Pause all' }));
        expect(fake.bridge.pause).toHaveBeenCalledWith(PROFILE, `media-${OTHER}`);
    });

    it('asks before removing something that is saved', async () => {
        const fake = await show(each => each.put(savedDownload(bookInfo())));
        fireEvent.contextMenu(screen.getByText('Night Train'));
        fireEvent.click(await screen.findByText('Remove download'));
        expect(await screen.findByText('Remove this download?')).toBeTruthy();
        expect(fake.bridge.remove).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: 'Remove' }));
        await vi.waitFor(() => expect(fake.bridge.remove).toHaveBeenCalledWith(PROFILE, `media-${bookInfo().id}`));
    });
});
