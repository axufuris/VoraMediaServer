import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import SkipMarkerFields from './SkipMarkerFields';
import type { MarkerSource } from './markerSources';
import type { PluginVM } from '../../../api/System/pluginAdminService';

const getPlugins = vi.hoisted(() => vi.fn<() => Promise<Partial<PluginVM>[]>>());
vi.mock('../../../api/System/pluginAdminService', () => ({ pluginAdminService: { getPlugins } }));

const renderFields = (source: MarkerSource = 'ServerDetection') => {
    const onSourceChange = vi.fn<(source: MarkerSource) => void>();
    render(
        <MemoryRouter>
            <SkipMarkerFields
                source={source}
                onSourceChange={onSourceChange}
                findOnPlaybackSwitch={<span>playback switch</span>}
            />
        </MemoryRouter>,
    );
    return { onSourceChange };
};

describe('SkipMarkerFields', () => {
    beforeEach(() => {
        getPlugins.mockReset();
        getPlugins.mockResolvedValue([{ id: 'theintrodb_markers', type: 'SkipMarkers', isEnabled: true }]);
    });

    it('offers the three marker sources, starting on this server', () => {
        renderFields();

        const select = screen.getByLabelText('Marker source');
        expect(select).toHaveValue('ServerDetection');
        expect(Array.from(select.querySelectorAll('option')).map(option => option.textContent))
            .toEqual(['Detect on this server', 'Online first, then this server', 'Online providers only']);
        expect(screen.getByText(/Nothing is sent anywhere/)).toBeInTheDocument();
        expect(screen.queryByRole('link', { name: 'Plugins' })).not.toBeInTheDocument();
        expect(screen.queryByText('playback switch')).not.toBeInTheDocument();
        expect(screen.queryByText(/never file names/)).not.toBeInTheDocument();
    });

    it('says what an online source sends and the limits without a key', () => {
        renderFields('OnlineOnly');

        expect(screen.getByText(/TMDB, TVDB or IMDb id, the season and episode numbers and the file’s length, never file names/)).toBeInTheDocument();
        expect(screen.getByText(/30 requests every 10 seconds and 2,000 title lookups a day/)).toBeInTheDocument();
    });

    it('points an online source at the Plugins page and shows the playback switch', () => {
        renderFields('OnlinePreferred');

        expect(screen.getByText(/Anything not found, or not asked about yet, is detected on this server/)).toBeInTheDocument();
        expect(screen.getByText(/System Settings → Core → Online Markers/)).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Plugins' })).toHaveAttribute('href', '/admin/plugins');
        expect(screen.getByText('playback switch')).toBeInTheDocument();
    });

    it('warns when an online source has no marker provider turned on', async () => {
        getPlugins.mockResolvedValue([{ id: 'theintrodb_markers', type: 'SkipMarkers', isEnabled: false }]);
        renderFields('OnlineOnly');

        expect(await screen.findByRole('alert')).toHaveTextContent('No marker provider is turned on');
    });

    it('does not warn when a marker provider is on, or for this server', async () => {
        renderFields('OnlinePreferred');
        await screen.findByText('playback switch');
        expect(getPlugins).toHaveBeenCalled();
        expect(screen.queryByRole('alert')).not.toBeInTheDocument();
    });

    it('asks for no plugins when markers are detected on this server', () => {
        renderFields('ServerDetection');

        expect(getPlugins).not.toHaveBeenCalled();
    });

    it('sends the picked source back', () => {
        const { onSourceChange } = renderFields('ServerDetection');

        fireEvent.change(screen.getByLabelText('Marker source'), { target: { value: 'OnlineOnly' } });

        expect(onSourceChange).toHaveBeenCalledWith('OnlineOnly');
    });
});
