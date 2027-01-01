import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { AxiosError, AxiosHeaders } from 'axios';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import ClientDefaultsPage from './ClientDefaultsPage';
import { DialogProvider } from '../../dialogs';
import type { ClientDefaultsVM } from '../../api/System/clientDefaultsService';

const mocks = vi.hoisted(() => ({
    get: vi.fn(),
    save: vi.fn(),
}));

vi.mock('../../api/System/clientDefaultsService', () => ({
    clientDefaultsService: { get: mocks.get, save: mocks.save },
}));

const defaults: ClientDefaultsVM = {
    playback: { autoSkipIntro: false, autoSkipCredits: false, autoPlayNext: true, upNextOrder: 'WhereILeftOff', episodeLayout: 'Row', minimumCreditsSceneSeconds: 15 },
    tracks: { audioLanguage: null, subtitleLanguage: null, subtitleMode: null, preferHearingImpairedSubtitles: false, serverLanguage: 'eng', serverSubtitleMode: 'Smart' },
    librarySort: { sort: null, descending: false },
    reading: { spoilerGuard: false, linkedEditionsShareMarks: true, autoPlayNextBook: false },
    device: { bitrate: 0, maxResolution: 0, skipBackSeconds: 10, skipForwardSeconds: 30, volumeStepPercent: 5, soundOnClick: true, soundOnNavOpen: true, soundOnMove: true, confirmExit: true, autoPlayTrailers: true, continueWatchingTiles: 'Posters', titleLogos: true },
};

const renderPage = () => render(
    <DialogProvider>
        <MemoryRouter initialEntries={['/admin/server/s1/client-defaults']}>
            <Routes>
                <Route path="/admin/server/:serverId/client-defaults" element={<ClientDefaultsPage />} />
            </Routes>
        </MemoryRouter>
    </DialogProvider>,
);

describe('ClientDefaultsPage', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => m.mockReset());
        mocks.get.mockResolvedValue(defaults);
    });

    it('says what the defaults are for, and shows the current ones', async () => {
        renderPage();

        expect(await screen.findByLabelText('Audio language')).toHaveValue('');
        expect(screen.getByRole('heading', { name: 'New Profile Defaults' })).toBeInTheDocument();
        expect(screen.getByText(/A profile that already exists keeps what it has/)).toBeInTheDocument();
        expect(mocks.get).toHaveBeenCalledWith('s1');
    });

    it('saves a new default for the server and confirms it', async () => {
        mocks.save.mockResolvedValue({ ...defaults, tracks: { ...defaults.tracks, audioLanguage: 'spa' } });
        renderPage();

        fireEvent.change(await screen.findByLabelText('Audio language'), { target: { value: 'spa' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save defaults' }));

        await waitFor(() => expect(mocks.save).toHaveBeenCalledWith(expect.objectContaining({
            tracks: expect.objectContaining({ audioLanguage: 'spa' }),
        }), 's1'));
        expect(await screen.findByRole('status')).toHaveTextContent('Saved the client defaults.');
    });

    it('says the new-profile defaults are copied and the device defaults are followed', async () => {
        renderPage();

        expect(await screen.findByRole('heading', { name: 'New profiles start with' })).toBeInTheDocument();
        expect(screen.getByRole('heading', { name: 'Devices that have not set their own' })).toBeInTheDocument();
        expect(screen.getByText(/reaches those devices straight away/)).toBeInTheDocument();
    });

    it('saves the device defaults on their own, leaving the profile defaults out of the request', async () => {
        mocks.save.mockResolvedValue({ ...defaults, device: { ...defaults.device, bitrate: 20, skipBackSeconds: 30, skipForwardSeconds: 15 } });
        renderPage();

        fireEvent.change(await screen.findByLabelText('Maximum bitrate'), { target: { value: '20' } });
        fireEvent.change(screen.getByLabelText('Skip back'), { target: { value: '30' } });
        fireEvent.change(screen.getByLabelText('Skip forward'), { target: { value: '15' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save device defaults' }));

        await waitFor(() => expect(mocks.save).toHaveBeenCalledWith({
            device: { bitrate: 20, maxResolution: 0, skipBackSeconds: 30, skipForwardSeconds: 15, volumeStepPercent: 5, soundOnClick: true, soundOnNavOpen: true, soundOnMove: true, confirmExit: true, autoPlayTrailers: true, continueWatchingTiles: 'Posters', titleLogos: true },
        }, 's1'));
        expect(await screen.findByRole('status')).toHaveTextContent('Saved the device defaults.');
    });

    it('turns title logos off for devices that have not set their own', async () => {
        mocks.save.mockResolvedValue({ ...defaults, device: { ...defaults.device, titleLogos: false } });
        renderPage();

        fireEvent.click(await screen.findByLabelText('Show title logos in place of names'));
        fireEvent.click(screen.getByRole('button', { name: 'Save device defaults' }));

        await waitFor(() => expect(mocks.save).toHaveBeenCalledWith({ device: expect.objectContaining({ titleLogos: false }) }, 's1'));
    });

    it('says when the defaults cannot be read', async () => {
        mocks.get.mockRejectedValue(new AxiosError('Request failed', 'ERR_BAD_REQUEST', undefined, undefined, { status: 404, statusText: 'Not Found', headers: {}, config: { headers: new AxiosHeaders() }, data: { title: 'Not found', detail: 'Only an admin can read the defaults.' } }));
        renderPage();

        expect(await screen.findByRole('alert')).toHaveTextContent('Only an admin can read the defaults.');
        expect(screen.queryByRole('button', { name: 'Save defaults' })).toBeNull();
    });
});
