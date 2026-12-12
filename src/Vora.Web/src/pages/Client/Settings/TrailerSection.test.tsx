import { afterEach, describe, expect, it } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { autoPlayTrailers } from '../../../utils/autoPlayTrailers';
import { StorageKeys } from '../../../utils/storageKeys';
import TrailerSection from './TrailerSection';

describe('TrailerSection', () => {
    afterEach(() => localStorage.clear());

    it('starts on when nothing is saved', () => {
        render(<TrailerSection />);
        expect(screen.getByLabelText('Auto-play trailers')).toBeChecked();
        expect(autoPlayTrailers()).toBe(true);
    });

    it('saves the choice on this device at once', () => {
        render(<TrailerSection />);
        fireEvent.click(screen.getByLabelText('Auto-play trailers'));
        expect(localStorage.getItem(StorageKeys.autoPlayTrailers)).toBe('false');
        expect(autoPlayTrailers()).toBe(false);

        fireEvent.click(screen.getByLabelText('Auto-play trailers'));
        expect(autoPlayTrailers()).toBe(true);
    });

    it('shows it turned off when it was saved off', () => {
        localStorage.setItem(StorageKeys.autoPlayTrailers, 'false');
        render(<TrailerSection />);
        expect(screen.getByLabelText('Auto-play trailers')).not.toBeChecked();
    });
});
