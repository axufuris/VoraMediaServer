import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import TrailerOverlay from './TrailerOverlay';

describe('TrailerOverlay', () => {
    it('focuses its Close button as a fill inside its own portal scope, outside the client wrapper', () => {
        const onClose = vi.fn();
        render(
            <div data-vora-client="">
                <TrailerOverlay trailer={{ name: 'Trailer', videoKey: 'abc', site: 'YouTube' }} onClose={onClose} />
            </div>
        );

        const close = screen.getByTitle('Close video');
        expect(close).toHaveClass('vora-focus-fill');
        expect(close).not.toHaveAttribute('style');
        expect(close.closest('[data-vora-portal]')).not.toBeNull();
        expect(close.closest('[data-vora-client]')).toBeNull();

        fireEvent.click(close);
        expect(onClose).toHaveBeenCalledTimes(1);
    });
});
