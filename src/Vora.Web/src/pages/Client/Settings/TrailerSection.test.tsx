import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import TrailerSection from './TrailerSection';

const phone = vi.hoisted(() => ({ isPhone: false }));
vi.mock('../../../hooks/useIsPhone', () => ({ useIsPhone: () => phone.isPhone }));

describe('TrailerSection', () => {
    it('shows the setting it is given', () => {
        const { rerender } = render(<TrailerSection on onChange={() => undefined} />);
        expect(screen.getByLabelText('Auto-play trailers')).toBeChecked();

        rerender(<TrailerSection on={false} onChange={() => undefined} />);
        expect(screen.getByLabelText('Auto-play trailers')).not.toBeChecked();
    });

    it('hands a change to the page, which saves it with the rest', () => {
        const onChange = vi.fn();
        render(<TrailerSection on onChange={onChange} />);

        fireEvent.click(screen.getByLabelText('Auto-play trailers'));

        expect(onChange).toHaveBeenCalledWith(false);
    });

    it('is left out on a phone, where trailers never play in the hero', () => {
        phone.isPhone = true;
        render(<TrailerSection on onChange={() => undefined} />);
        expect(screen.queryByLabelText('Auto-play trailers')).toBeNull();
        phone.isPhone = false;
    });
});
