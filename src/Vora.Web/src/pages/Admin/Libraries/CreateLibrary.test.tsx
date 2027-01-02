import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import CreateLibrary from './CreateLibrary';

const mocks = vi.hoisted(() => ({
    createLibrary: vi.fn(),
    getServerSettings: vi.fn(),
    alert: vi.fn(),
}));

vi.mock('../../../api/Media/libraryAdminService', () => ({ libraryAdminService: { createLibrary: mocks.createLibrary, findSharedFolders: () => Promise.resolve([]) } }));
vi.mock('../../../api/System/pluginAdminService', () => ({
    pluginAdminService: {
        getMetadataProviders: () => Promise.resolve([]),
        getRatingsProviders: () => Promise.resolve([]),
        getArtworkProviders: () => Promise.resolve([]),
        getPlugins: () => Promise.resolve([{ id: 'theintrodb_markers', type: 'SkipMarkers', isEnabled: true }]),
    },
}));
vi.mock('../../../api/System/systemSettingsAdminService', () => ({
    systemSettingsAdminService: { getServerSettings: mocks.getServerSettings },
}));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ alert: mocks.alert, confirm: vi.fn() }) }));

const movieLabel = 'Enable intro detection (studio logos and opening titles)';

const renderCreate = async () => {
    render(
        <MemoryRouter>
            <CreateLibrary />
        </MemoryRouter>,
    );
    await waitFor(() => expect(mocks.getServerSettings).toHaveBeenCalled());
};

describe('CreateLibrary intro detection', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => m.mockReset());
        mocks.getServerSettings.mockResolvedValue({ runDetections: 1, videoThumbnailGeneration: 0 });
        mocks.createLibrary.mockResolvedValue(undefined);
    });

    it('offers the intro checkbox on a movie library, on by default from the server setting', async () => {
        await renderCreate();

        await waitFor(() => expect(screen.getByLabelText(movieLabel)).toBeChecked());
    });

    it('sends the choice when the admin turns it off', async () => {
        await renderCreate();
        await waitFor(() => expect(screen.getByLabelText(movieLabel)).toBeChecked());

        fireEvent.click(screen.getByLabelText(movieLabel));
        fireEvent.change(screen.getByPlaceholderText('e.g. Movies, Kids TV'), { target: { value: 'Films' } });
        fireEvent.click(screen.getByRole('button', { name: 'Create library' }));

        await waitFor(() => expect(mocks.createLibrary).toHaveBeenCalledWith(
            expect.objectContaining({ type: 1, enableIntroDetection: false }),
            undefined,
        ));
    });

    it('ticks intro and credits for the online source even when detection is off server-wide', async () => {
        mocks.getServerSettings.mockResolvedValue({ runDetections: 0, videoThumbnailGeneration: 0 });
        await renderCreate();

        await waitFor(() => expect(screen.getByLabelText(movieLabel)).toBeChecked());
        expect(screen.getByLabelText('Enable credits detection')).toBeChecked();
        fireEvent.change(screen.getByPlaceholderText('e.g. Movies, Kids TV'), { target: { value: 'Films' } });
        fireEvent.click(screen.getByRole('button', { name: 'Create library' }));

        await waitFor(() => expect(mocks.createLibrary).toHaveBeenCalledWith(
            expect.objectContaining({ markerSource: 'OnlinePreferred', enableIntroDetection: true, enableCreditsDetection: true }),
            undefined,
        ));
    });

    it('starts a new library on online markers first, then this server', async () => {
        await renderCreate();

        expect(screen.getByLabelText('Marker source')).toHaveValue('OnlinePreferred');
        fireEvent.change(screen.getByPlaceholderText('e.g. Movies, Kids TV'), { target: { value: 'Films' } });
        fireEvent.click(screen.getByRole('button', { name: 'Create library' }));

        await waitFor(() => expect(mocks.createLibrary).toHaveBeenCalledWith(
            expect.objectContaining({ type: 1, markerSource: 'OnlinePreferred' }),
            undefined,
        ));
    });
});

describe('CreateLibrary comics', () => {
    beforeEach(() => {
        Object.values(mocks).forEach(m => m.mockReset());
        mocks.getServerSettings.mockResolvedValue({ runDetections: 1, videoThumbnailGeneration: 0 });
        mocks.createLibrary.mockResolvedValue(undefined);
    });

    it('offers to read comics ahead, off until the admin turns it on', async () => {
        await renderCreate();
        fireEvent.click(await screen.findByRole('button', { name: /Movies/ }));
        fireEvent.click(await screen.findByText('Comics'));

        const ahead = await screen.findByLabelText('Read comics ahead for Read aloud');
        expect(ahead).not.toBeChecked();
        fireEvent.click(ahead);
        fireEvent.change(screen.getAllByPlaceholderText(/^e\.g\./)[0], { target: { value: 'Comics' } });
        fireEvent.click(screen.getByRole('button', { name: 'Create library' }));

        await waitFor(() => expect(mocks.createLibrary).toHaveBeenCalledWith(
            expect.objectContaining({ type: 8, readComicTextAhead: true }),
            undefined,
        ));
    });
});
