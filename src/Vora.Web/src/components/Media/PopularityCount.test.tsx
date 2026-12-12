import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import PopularityCount from './PopularityCount';

describe('PopularityCount', () => {
    it('names ListenBrainz for a ListenBrainz figure', () => {
        render(<PopularityCount value={283512} source="ListenBrainz" unit="listeners" />);

        expect(screen.getByRole('img', { name: 'ListenBrainz' })).toBeInTheDocument();
        expect(screen.getByTitle('283,512 listeners on ListenBrainz')).toBeInTheDocument();
    });

    it('names Last.fm for a Last.fm figure', () => {
        render(<PopularityCount value={4100000} source="LastFm" unit="plays" />);

        expect(screen.getByRole('img', { name: 'Last.fm' })).toBeInTheDocument();
        expect(screen.getByTitle('4,100,000 plays on Last.fm')).toBeInTheDocument();
    });

    it('treats a figure with no source as Last.fm, as older servers send it', () => {
        render(<PopularityCount value={12} unit="listeners" />);

        expect(screen.getByRole('img', { name: 'Last.fm' })).toBeInTheDocument();
    });

    it('shows nothing without a figure', () => {
        const { container } = render(<PopularityCount value={null} source="ListenBrainz" unit="listeners" />);

        expect(container).toBeEmptyDOMElement();
    });
});
