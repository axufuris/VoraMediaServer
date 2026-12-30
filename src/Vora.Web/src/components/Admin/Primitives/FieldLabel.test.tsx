import { describe, expect, it } from 'vitest';
import { render, screen } from '@testing-library/react';
import FieldLabel from './FieldLabel';

describe('FieldLabel', () => {
    it('keeps the info button out of the name of the field', () => {
        render(<><FieldLabel htmlFor="port" info="Usually 587.">Port</FieldLabel><input id="port" /></>);
        expect(screen.getByRole('textbox')).toHaveAccessibleName('Port');
        expect(screen.getByRole('button', { name: 'About Port' })).toBeInTheDocument();
    });

    it('has no info button when there is nothing to explain', () => {
        render(<FieldLabel>Port</FieldLabel>);
        expect(screen.queryByRole('button')).toBeNull();
    });
});
