import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import TitleLogosSection from './TitleLogosSection';

describe('TitleLogosSection', () => {
    it('shows the setting it is given', () => {
        const { rerender } = render(<TitleLogosSection on onChange={() => undefined} />);
        expect(screen.getByLabelText('Show title logos')).toBeChecked();

        rerender(<TitleLogosSection on={false} onChange={() => undefined} />);
        expect(screen.getByLabelText('Show title logos')).not.toBeChecked();
    });

    it('hands a change to the page, which saves it with the rest', () => {
        const onChange = vi.fn();
        render(<TitleLogosSection on onChange={onChange} />);

        fireEvent.click(screen.getByLabelText('Show title logos'));

        expect(onChange).toHaveBeenCalledWith(false);
    });
});
