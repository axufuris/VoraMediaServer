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

    it.each([
        { device: 'web', size: undefined, names: 'shown' },
        { device: 'web', size: 'icons', names: 'hidden' },
        { device: 'tv', size: undefined, names: 'shown' },
        { device: 'tv', size: 'icons', names: 'hidden' },
    ] as const)('keeps a hiding $device menu off the page until it is open, size $size', ({ device, size, names }) => {
        const manifest = { ...BUILT_IN_CLIENT_TEMPLATES[0], style: { navigation: { size, autoHide: true } } };
        const show = (isMenuOpen: boolean) => <TemplatePreviewScreen manifest={manifest} page="home" device={device} isMenuOpen={isMenuOpen} onToggleMenu={() => {}} />;
        const { rerender } = render(show(false));
        const menu = screen.getByRole('navigation', { name: 'Sample menu', hidden: true });
        expect(menu.classList.contains('invisible')).toBe(true);

        rerender(show(true));

        expect(menu.classList.contains('invisible')).toBe(false);
        expect(menu.querySelector('button[title] span')!.classList.contains('sr-only') ? 'hidden' : 'shown').toBe(names);
    });

    it.each(['web', 'tv'] as const)('opens a %s menu that shrinks over the page, with its names', device => {
        const manifest = { ...BUILT_IN_CLIENT_TEMPLATES[0], style: { navigation: { size: 'full' as const, autoCollapse: true } } };
        const show = (isMenuOpen: boolean) => <TemplatePreviewScreen manifest={manifest} page="home" device={device} isMenuOpen={isMenuOpen} onToggleMenu={() => {}} />;
        const { rerender } = render(show(false));
        const menu = screen.getByRole('navigation', { name: 'Sample menu' });
        const names = () => menu.querySelector('button[title] span')!.classList.contains('sr-only') ? 'hidden' : 'shown';
        const room = menu.parentElement!.style.width;
        expect(names()).toBe('hidden');
        expect(screen.queryByRole('button', { name: 'Open the menu' })).toBeNull();

        rerender(show(true));

        expect(names()).toBe('shown');
        expect(menu.parentElement!.style.width).toBe(room);
    });

    it('gives a web menu of icons only no button to open it', () => {
        const manifest = { ...BUILT_IN_CLIENT_TEMPLATES[0], style: { navigation: { size: 'icons' as const } } };
        render(<TemplatePreviewScreen manifest={manifest} page="home" device="web" isMenuOpen={false} onToggleMenu={() => {}} />);
        expect(screen.queryByRole('button', { name: 'Open the menu' })).toBeNull();
    });

    const pageOn = (page: 'home' | 'library' | 'title' | 'season', device: 'web' | 'tv' | 'tablet' | 'phone') =>
        render(<TemplatePreviewScreen manifest={BUILT_IN_CLIENT_TEMPLATES[0]} page={page} device={device} isMenuOpen={false} onToggleMenu={() => {}} />);

    it.each([
        { device: 'web', hasHero: false },
        { device: 'tv', hasHero: true },
        { device: 'tablet', hasHero: true },
        { device: 'phone', hasHero: false },
    ] as const)('shows a featured title on Home of the $device: $hasHero', ({ device, hasHero }) => {
        pageOn('home', device);
        expect(screen.queryByRole('region', { name: 'Featured' }) !== null).toBe(hasHero);
        expect(screen.getByText('Recently Added Movies')).toBeTruthy();
    });

    it.each([{ hasPicture: true }, { hasPicture: false }])('fades the top of the tablet hero only over a picture: $hasPicture', ({ hasPicture }) => {
        const [first] = BUILT_IN_CLIENT_TEMPLATES;
        const manifest = { ...first, backgrounds: hasPicture ? { canvas: { image: '/city.jpg' } } : undefined };
        render(<TemplatePreviewScreen manifest={manifest} page="home" device="tablet" isMenuOpen={false} onToggleMenu={() => {}} />);
        expect(screen.getByTestId('tablet-hero-art').style.maskImage !== '').toBe(hasPicture);
    });

    it('features the poster picked on the TV', () => {
        pageOn('home', 'tv');
        const featured = screen.getByRole('region', { name: 'Featured' });
        expect(featured.textContent).toContain('Night Ferry');

        fireEvent.click(screen.getAllByText('Copper Sky').at(-1)!);

        expect(featured.textContent).toContain('Copper Sky');
    });

    it.each(['web', 'tv', 'tablet', 'phone'] as const)('moves between the show and its seasons on the %s', device => {
        pageOn('season', device);
        expect(screen.getByText('Episodes')).toBeTruthy();

        fireEvent.click(screen.getByRole('button', { name: /^Show/ }));

        expect(screen.queryByText('Episodes')).toBeNull();
        expect(screen.getByText('Seasons')).toBeTruthy();
    });

    it.each(['web', 'tv', 'tablet', 'phone'] as const)('draws a library and a title on the %s', device => {
        pageOn('library', device).unmount();
        pageOn('title', device);
        expect(screen.getByRole('heading', { name: 'Harbor Lights' })).toBeTruthy();
        expect(screen.getByText('More like this')).toBeTruthy();
    });

    it.each(['tablet', 'phone'] as const)('has a back button and no menu on a title of the %s', device => {
        pageOn('title', device);
        expect(screen.getByRole('button', { name: 'Back' })).toBeTruthy();
        expect(screen.queryByRole('button', { name: 'Open the menu' })).toBeNull();
    });
});
