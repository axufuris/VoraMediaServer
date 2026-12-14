import { describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import SkipMarkerFields from './SkipMarkerFields';
import type { MarkerSource } from './markerSources';

const renderFields = (source: MarkerSource = 'ServerDetection', findOnPlayback = false) => {
    const onSourceChange = vi.fn<(source: MarkerSource) => void>();
    const onFindOnPlaybackChange = vi.fn<(find: boolean) => void>();
    render(
        <MemoryRouter>
            <SkipMarkerFields
                source={source}
                findOnPlayback={findOnPlayback}
                onSourceChange={onSourceChange}
                onFindOnPlaybackChange={onFindOnPlaybackChange}
            />
        </MemoryRouter>,
    );
    return { onSourceChange, onFindOnPlaybackChange };
};

describe('SkipMarkerFields', () => {
    it('offers the four marker sources, starting on this server', () => {
        renderFields();

        const select = screen.getByLabelText('Marker source');
        expect(select).toHaveValue('ServerDetection');
        expect(Array.from(select.querySelectorAll('option')).map(option => option.textContent))
            .toEqual(['Off', 'Detect on this server', 'Online first, then this server', 'Online providers only']);
        expect(screen.getByText(/Nothing is sent anywhere/)).toBeInTheDocument();
        expect(screen.queryByRole('link', { name: 'Plugins' })).not.toBeInTheDocument();
    });

    it('points an online source at the Plugins page', () => {
        renderFields('OnlinePreferred');

        expect(screen.getByText(/only looks for an intro or credits no provider had/)).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Plugins' })).toHaveAttribute('href', '/admin/plugins');
        expect(screen.getByText(/ask online first, then detect/)).toBeInTheDocument();
    });

    it('sends the picked source and the playback switch back', () => {
        const { onSourceChange, onFindOnPlaybackChange } = renderFields('ServerDetection');

        fireEvent.change(screen.getByLabelText('Marker source'), { target: { value: 'OnlineOnly' } });
        fireEvent.click(screen.getByLabelText('Find markers on playback'));

        expect(onSourceChange).toHaveBeenCalledWith('OnlineOnly');
        expect(onFindOnPlaybackChange).toHaveBeenCalledWith(true);
    });

    it('hides the playback switch while markers are off', () => {
        renderFields('Off', true);

        expect(screen.queryByLabelText('Find markers on playback')).not.toBeInTheDocument();
    });
});
