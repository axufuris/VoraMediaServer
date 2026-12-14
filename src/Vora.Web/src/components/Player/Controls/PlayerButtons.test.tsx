import { describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { SkipButton } from './PlayerButtons';

describe('SkipButton', () => {
    it.each(['sm', 'lg'] as const)('shows how far it skips at %s size and names it', size => {
        const onClick = vi.fn();
        render(<SkipButton seconds={15} direction="forward" size={size} onClick={onClick} />);

        const button = screen.getByRole('button', { name: 'Forward 15s' });
        expect(button).toHaveTextContent('15');
        fireEvent.click(button);
        expect(onClick).toHaveBeenCalledOnce();
    });
});
