import { render } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import LibraryHero from './LibraryHero';

describe('LibraryHero', () => {
    it('asks for small copies of the pictures behind the title, not the originals', () => {
        const { container } = render(
            <LibraryHero
                library={{ name: 'Movies', type: 'Movie' }}
                totalItems={2}
                totalCollections={0}
                samplePosters={['https://image.tmdb.org/t/p/original/one.jpg', '/sample/two.jpg']}
            />
        );

        const pictures = [...container.querySelectorAll<HTMLElement>('div')].map(e => e.style.backgroundImage).filter(v => v.startsWith('url('));

        expect(pictures).toEqual([
            'url("/api/artwork/thumb?w=780&kind=backdrop&src=https%3A%2F%2Fimage.tmdb.org%2Ft%2Fp%2Foriginal%2Fone.jpg")',
            'url("/sample/two.jpg")',
        ]);
    });
});
