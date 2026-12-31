import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import ArtistBiography from './ArtistBiography';
import { stubTextHeights } from '../../../../test/textHeights';

afterEach(() => vi.restoreAllMocks());

describe('ArtistBiography', () => {
    it('credits its source and expands a long biography on request', () => {
        stubTextHeights({ full: 400, shown: 80 });
        render(<ArtistBiography text={'Daft Punk were a French duo. '.repeat(30)} source="LastFm" />);

        expect(screen.getByRole('heading', { name: 'About' })).toBeInTheDocument();
        expect(screen.getByText('From Last.fm')).toBeInTheDocument();
        const toggle = screen.getByRole('button', { name: 'Show more' });
        expect(toggle).toHaveAttribute('aria-expanded', 'false');

        fireEvent.click(toggle);

        expect(screen.getByRole('button', { name: 'Show less' })).toHaveAttribute('aria-expanded', 'true');
    });

    it('credits Wikipedia for a biography from Wikipedia', () => {
        render(<ArtistBiography text="Radiohead are an English rock band." source="Wikipedia" />);

        expect(screen.getByText('From Wikipedia')).toBeInTheDocument();
    });

    it('credits nobody for a biography an admin wrote', () => {
        render(<ArtistBiography text="Written here." />);

        expect(screen.queryByText(/^From /)).toBeNull();
    });

    it('offers no toggle for a short biography', () => {
        render(<ArtistBiography text="A short one." />);

        expect(screen.queryByRole('button')).toBeNull();
    });
});
