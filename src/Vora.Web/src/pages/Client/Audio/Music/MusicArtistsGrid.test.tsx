import { describe, it, expect, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import type { ArtistVM } from '../../../../api/Music/musicService';
import MusicArtistsGrid from './MusicArtistsGrid';

const artistList = (count: number) => Array.from({ length: count }, (_, i) => ({ id: `a${i}`, name: `Artist ${i}` }) as ArtistVM);

describe('MusicArtistsGrid', () => {
    it('draws every artist of a large library, and opens the last one', async () => {
        const onOpen = vi.fn();
        const artists = artistList(400);
        const { container } = render(<MusicArtistsGrid isLoading={false} artists={artists} isServerAdmin={false} onOpenArtist={onOpen} onEditArtist={vi.fn()} />);

        await waitFor(() => expect(container.querySelectorAll('.vora-media-card')).toHaveLength(400), { timeout: 10_000 });
        fireEvent.click(container.querySelectorAll('.vora-media-card')[399]);
        expect(onOpen).toHaveBeenCalledWith(artists[399]);
    }, 15_000);

    it('drops an artist that has gone after a refresh', async () => {
        const props = { isLoading: false, isServerAdmin: true, onOpenArtist: vi.fn(), onEditArtist: vi.fn() };
        const { rerender } = render(<MusicArtistsGrid {...props} artists={artistList(3)} />);
        expect(screen.getByRole('button', { name: 'Edit Artist 2' })).toBeTruthy();

        rerender(<MusicArtistsGrid {...props} artists={artistList(2)} />);
        await waitFor(() => expect(screen.queryByRole('button', { name: 'Edit Artist 2' })).toBeNull());
        expect(screen.getByRole('button', { name: 'Edit Artist 1' })).toBeTruthy();
    });
});
