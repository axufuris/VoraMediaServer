import { describe, it, expect, afterEach, vi } from 'vitest';
import { cleanup, render, screen } from '@testing-library/react';
import type { MediaExtra, MediaVideo } from '../../api/Media/mediaService';
import MediaExtrasRow from './MediaExtrasRow';

vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => ({ playMedia: vi.fn() }) }));
vi.mock('../../api/Streaming/streamingService', () => ({ streamingService: { startExtraSession: vi.fn() } }));

const teaser: MediaExtra = { id: 'extra-1', title: 'Teaser', extraType: 'Trailer', thumbnailUrl: '/api/artwork/extra/extra-1' };
const makingOf: MediaExtra = { id: 'extra-2', title: 'Making Of', extraType: 'BehindTheScenes', thumbnailUrl: '/api/artwork/extra/extra-2' };

describe('MediaExtrasRow', () => {
    afterEach(cleanup);

    it('shows each local extra with the thumbnail the server made for it', () => {
        render(<MediaExtrasRow videos={[]} extras={[teaser, makingOf]} />);

        expect(screen.getByAltText('Teaser')).toHaveAttribute('src', '/api/artwork/extra/extra-1');
        expect(screen.getByAltText('Making Of')).toHaveAttribute('src', '/api/artwork/extra/extra-2');
    });

    it('marks a video that plays from YouTube with its logo, and nothing else', () => {
        const videos: MediaVideo[] = [
            { videoKey: 'yt-trailer', name: 'Official Trailer', site: 'YouTube', type: 'Trailer', isOfficial: true },
            { videoKey: '12345', name: 'Elsewhere', site: 'Vimeo', type: 'Trailer', isOfficial: false },
        ];
        render(<MediaExtrasRow videos={videos} extras={[teaser]} />);

        const mark = screen.getByRole('img', { name: 'YouTube' });
        expect(screen.getByRole('button', { name: /Official Trailer/ })).toContainElement(mark);
        expect(screen.getByRole('button', { name: /Elsewhere/ })).not.toContainElement(mark);
        expect(screen.getByRole('button', { name: /Teaser/ })).not.toContainElement(mark);
    });

    it("lists a season's own files and links before its show's, and captions only the show's", () => {
        const showTrailer: MediaExtra = { id: 'show-trailer', title: 'Show Trailer', extraType: 'Trailer', thumbnailUrl: '/api/artwork/extra/show-trailer', fromShow: true };
        const videos: MediaVideo[] = [
            { videoKey: 'show-teaser', name: 'Show Teaser', site: 'YouTube', type: 'Teaser', isOfficial: true, fromShow: true },
            { videoKey: 'season-teaser', name: 'Season Teaser', site: 'YouTube', type: 'Teaser', isOfficial: true },
        ];
        const { container } = render(<MediaExtrasRow videos={videos} extras={[showTrailer, teaser]} />);

        expect([...container.querySelectorAll('img[alt]')].map(image => image.getAttribute('alt'))).toEqual(
            ['Teaser', 'Season Teaser', 'Show Trailer', 'Show Teaser']);
        expect(screen.getByRole('button', { name: /Show Trailer/ })).toHaveTextContent('From the show');
        expect(screen.getByRole('button', { name: /Show Teaser/ })).toHaveTextContent('From the show');
        expect(screen.getByRole('button', { name: /Season Teaser/ })).not.toHaveTextContent('From the show');
        expect(screen.getAllByText('From the show')).toHaveLength(2);
    });

    it('keeps the placeholder for an extra the server sent no thumbnail for', () => {
        render(<MediaExtrasRow videos={[]} extras={[{ ...teaser, thumbnailUrl: undefined }]} />);

        expect(screen.getByText('Teaser')).toBeInTheDocument();
        expect(screen.queryByRole('img')).not.toBeInTheDocument();
    });
});
