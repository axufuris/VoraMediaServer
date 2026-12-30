import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { BUILT_IN_CLIENT_TEMPLATES } from '../../../theme/builtInClientTemplates';
import TemplatePreviewScreen from './TemplatePreviewScreen';

describe('TemplatePreviewScreen', () => {
    it('shows a season with the show and season pills, and moves between them', () => {
        render(<TemplatePreviewScreen manifest={BUILT_IN_CLIENT_TEMPLATES[0]} page="season" device="web" />);
        expect(screen.getByRole('button', { name: 'Season 1' }).getAttribute('aria-current')).toBe('page');
        expect(screen.getByText('Episodes')).toBeTruthy();

        fireEvent.click(screen.getByRole('button', { name: /^Show/ }));
        expect(screen.getByRole('button', { name: /^Show/ }).getAttribute('aria-current')).toBe('page');
        expect(screen.queryByText('Episodes')).toBeNull();
    });
});
