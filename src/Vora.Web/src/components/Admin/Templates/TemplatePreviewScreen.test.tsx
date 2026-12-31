import { fireEvent, render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { BUILT_IN_CLIENT_TEMPLATES } from '../../../theme/builtInClientTemplates';
import TemplatePreviewScreen from './TemplatePreviewScreen';

describe('TemplatePreviewScreen', () => {
    it('shows a season with the show and season pills, and moves between them', () => {
        render(<TemplatePreviewScreen manifest={BUILT_IN_CLIENT_TEMPLATES[0]} page="season" device="web" isMenuOpen onToggleMenu={() => {}} />);
        expect(screen.getByRole('button', { name: 'Season 1' }).getAttribute('aria-current')).toBe('page');
        expect(screen.getByText('Episodes')).toBeTruthy();

        fireEvent.click(screen.getByRole('button', { name: /^Show/ }));
        expect(screen.getByRole('button', { name: /^Show/ }).getAttribute('aria-current')).toBe('page');
        expect(screen.queryByText('Episodes')).toBeNull();
    });

    it.each([
        { device: 'web', isMenuOpen: false, names: 'hidden' },
        { device: 'web', isMenuOpen: true, names: 'shown' },
        { device: 'tv', isMenuOpen: false, names: 'hidden' },
        { device: 'tv', isMenuOpen: true, names: 'shown' },
        { device: 'tablet', isMenuOpen: false, names: 'no menu' },
        { device: 'phone', isMenuOpen: true, names: 'shown' },
    ] as const)('draws the $device menu, open $isMenuOpen, with its names $names', ({ device, isMenuOpen, names }) => {
        render(<TemplatePreviewScreen manifest={BUILT_IN_CLIENT_TEMPLATES[0]} page="home" device={device} isMenuOpen={isMenuOpen} onToggleMenu={() => {}} />);
        const menu = screen.queryByRole('navigation', { name: 'Sample menu' });
        const name = menu?.querySelector('button[title] span');
        expect(menu ? (name!.classList.contains('sr-only') ? 'hidden' : 'shown') : 'no menu').toBe(names);
    });

    it('gives a web menu of icons only no button to open it', () => {
        const manifest = { ...BUILT_IN_CLIENT_TEMPLATES[0], style: { navigation: { size: 'icons' as const } } };
        render(<TemplatePreviewScreen manifest={manifest} page="home" device="web" isMenuOpen={false} onToggleMenu={() => {}} />);
        expect(screen.queryByRole('button', { name: 'Open the menu' })).toBeNull();
    });
});
