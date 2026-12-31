import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import Segmented from './Segmented';

const OPTIONS = [{ value: 'movies', label: 'Movies' }, { value: 'music', label: 'Music' }];

describe('Segmented', () => {
    it('draws every filter as a chip, on or off, and says which are on', () => {
        const onSelect = vi.fn();
        render(<Segmented label="Libraries" value={['movies']} onSelect={onSelect} options={OPTIONS} />);

        const off = screen.getByRole('button', { name: 'Music' });
        expect(screen.getByRole('button', { name: 'Movies' })).toHaveAttribute('aria-pressed', 'true');
        expect(off).toHaveAttribute('aria-pressed', 'false');
        expect(off).toHaveClass('vora-chip', 'vora-pill');

        fireEvent.click(off);
        expect(onSelect).toHaveBeenCalledWith('music');
    });

    it('is a radio group when only one can be on', () => {
        render(<Segmented label="Show" value="music" onSelect={() => undefined} options={OPTIONS} />);

        expect(screen.getByRole('radiogroup', { name: 'Show' })).toBeInTheDocument();
        expect(screen.getByRole('radio', { name: 'Music' })).toHaveAttribute('aria-checked', 'true');
    });
});
