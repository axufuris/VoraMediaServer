import { describe, it, expect, vi } from 'vitest';
import { render, screen, fireEvent } from '@testing-library/react';
import MediaCard from './MediaCard';
import { readFileSync } from 'node:fs';

const appCss = readFileSync('src/index.css', 'utf8');
const tokensCss = readFileSync('src/styles/tokens.css', 'utf8');

describe('MediaCard', () => {
    const defaults = { title: 'Test Title' };

    it('renders title and caption lines', () => {
        render(<MediaCard {...defaults} captionLines={['2024', 'Directors Cut']} />);
        expect(screen.getByText('Test Title')).toBeInTheDocument();
        expect(screen.getByText('2024')).toBeInTheDocument();
        expect(screen.getByText('Directors Cut')).toBeInTheDocument();
    });

    it('captions itself from the item type when given an item', () => {
        render(<MediaCard item={{ type: 'Episode', title: 'Pilot', tvShowTitle: 'The Show', seasonNumber: 1, episodeNumber: 2 }} />);
        expect(screen.getByText('The Show')).toBeInTheDocument();
        expect(screen.getByText('S1 · E2')).toBeInTheDocument();
        expect(screen.getByText('Pilot')).toBeInTheDocument();
    });

    it('captions a collection with its item count', () => {
        render(<MediaCard item={{ type: 'Collection', title: 'Star Wars', itemCount: 11 }} />);
        expect(screen.getByText('11 items')).toBeInTheDocument();
    });

    it('renders the artwork when imageUrl is provided', () => {
        render(<MediaCard {...defaults} imageUrl="/img/poster.jpg" />);
        const img = screen.getByRole('img', { name: 'Test Title' }) as HTMLImageElement;
        expect(img.src).toContain('/img/poster.jpg');
    });

    it('draws a poster on a wide tile whole, over a blurred copy that screen readers skip', () => {
        const { container } = render(<MediaCard {...defaults} imageUrl="/img/poster.jpg" imageFit="portrait" shape="still" />);
        const images = Array.from(container.querySelectorAll('img'));
        expect(images).toHaveLength(2);
        expect(images[0].getAttribute('aria-hidden')).toBe('true');
        expect(images[0].getAttribute('alt')).toBe('');
        expect(screen.getByRole('img', { name: 'Test Title' }).className).toContain('object-contain');
    });

    it('falls back to the placeholder when a poster on a wide tile fails to load', () => {
        const { container } = render(<MediaCard {...defaults} imageUrl="/img/poster.jpg" imageFit="portrait" shape="still" />);
        fireEvent.error(screen.getByRole('img', { name: 'Test Title' }));
        expect(container.querySelector('img')).toBeNull();
    });

    it('renders the branded placeholder (no img element) when no imageUrl', () => {
        const { container } = render(<MediaCard {...defaults} />);
        expect(container.querySelector('img')).toBeNull();
    });

    it('renders a 4-image mosaic when mosaicUrls has at least 4 entries', () => {
        const { container } = render(<MediaCard {...defaults} mosaicUrls={['a.jpg', 'b.jpg', 'c.jpg', 'd.jpg']} />);
        const imgs = container.querySelectorAll('img');
        expect(imgs).toHaveLength(4);
        expect(imgs[0].src).toContain('a.jpg');
        expect(imgs[3].src).toContain('d.jpg');
    });

    it('renders a 2-image split when mosaicUrls has exactly 2 entries', () => {
        const { container } = render(<MediaCard {...defaults} mosaicUrls={['a.jpg', 'b.jpg']} imageUrl="/img/p.jpg" />);
        const imgs = container.querySelectorAll('img');
        expect(imgs).toHaveLength(2);
        expect(imgs[0].src).toContain('a.jpg');
    });

    it('falls back to the single image when mosaicUrls has fewer than 2 entries', () => {
        const { container } = render(<MediaCard {...defaults} mosaicUrls={['a.jpg']} imageUrl="/img/p.jpg" />);
        const imgs = container.querySelectorAll('img');
        expect(imgs).toHaveLength(1);
        expect(imgs[0].src).toContain('p.jpg');
    });

    it('fires onClick when the card is clicked', () => {
        const onClick = vi.fn();
        render(<MediaCard {...defaults} onClick={onClick} />);
        fireEvent.click(screen.getByText('Test Title'));
        expect(onClick).toHaveBeenCalledOnce();
    });

    it('shows the unplayed-count badge when count > 0', () => {
        render(<MediaCard {...defaults} unplayedCount={3} />);
        expect(screen.getByText('3')).toBeInTheDocument();
    });

    it('hides the unplayed-count badge when count is 0', () => {
        render(<MediaCard {...defaults} unplayedCount={0} />);
        expect(screen.queryByText('0')).toBeNull();
    });

    it('renders the played checkmark when isPlayed', () => {
        const { container } = render(<MediaCard {...defaults} isPlayed />);
        const paths = container.querySelectorAll('svg path');
        const hasCheck = Array.from(paths).some(p => p.getAttribute('d') === 'M5 13l4 4L19 7');
        expect(hasCheck).toBe(true);
    });

    it('renders a progress bar with width matching progressPercent', () => {
        const { container } = render(<MediaCard {...defaults} progressPercent={42} />);
        expect(container.querySelector('div[style*="width: 42%"]')).not.toBeNull();
    });

    it('does not render a progress bar when progressPercent is 0', () => {
        const { container } = render(<MediaCard {...defaults} progressPercent={0} />);
        expect(container.querySelector('div[style*="width: 0%"]')).toBeNull();
    });

    it('fires onDelete when the delete button is clicked', () => {
        const onDelete = vi.fn();
        render(<MediaCard {...defaults} onDelete={onDelete} />);
        fireEvent.click(screen.getByTitle('Delete'));
        expect(onDelete).toHaveBeenCalledOnce();
    });

    it('does not render a delete button without onDelete', () => {
        render(<MediaCard {...defaults} />);
        expect(screen.queryByTitle('Delete')).toBeNull();
    });

    it('fires onRemove when the remove button is clicked', () => {
        const onRemove = vi.fn();
        render(<MediaCard {...defaults} onRemove={onRemove} />);
        fireEvent.click(screen.getByTitle('Remove'));
        expect(onRemove).toHaveBeenCalledOnce();
    });

    it('draws a top-left badge inside the artwork', () => {
        const { container } = render(<MediaCard {...defaults} topLeftBadge={<span>Fav</span>} />);
        expect(container.querySelector('.vora-media-card-art')).toContainElement(screen.getByText('Fav'));
    });

    it('draws the given icon in the placeholder in place of the Vora mark', () => {
        render(<MediaCard {...defaults} placeholderIcon={<svg data-testid="glyph" />} />);
        expect(screen.getByRole('img', { name: 'Test Title' })).toContainElement(screen.getByTestId('glyph'));
    });

    it('draws the artwork rather than the placeholder icon when there is an image', () => {
        render(<MediaCard {...defaults} imageUrl="/img/logo.png" placeholderIcon={<svg data-testid="glyph" />} />);
        expect(screen.queryByTestId('glyph')).toBeNull();
    });

    it('opens its own menu on right-click without activating the card', () => {
        const onClick = vi.fn();
        const onMenu = vi.fn();
        render(<MediaCard {...defaults} onClick={onClick} onMenu={onMenu} />);

        const prevented = !fireEvent.contextMenu(screen.getByRole('button'), { clientX: 30, clientY: 40 });

        expect(prevented).toBe(true);
        expect(onMenu).toHaveBeenCalledWith({ x: 30, y: 40 });
        expect(onClick).not.toHaveBeenCalled();
    });

    it('leaves the browser menu alone without a menu', () => {
        render(<MediaCard {...defaults} onClick={vi.fn()} />);
        expect(fireEvent.contextMenu(screen.getByRole('button'))).toBe(true);
    });

    it.each([
        ['poster', '2 / 3'],
        ['still', '16 / 9'],
        ['square', '1 / 1'],
    ] as const)('applies the %s aspect ratio', (shape, expected) => {
        const { container } = render(<MediaCard {...defaults} shape={shape} />);
        const art = container.querySelector(`div[style*="aspect-ratio: ${expected}"]`);
        expect(art).not.toBeNull();
    });

    it('sizes from the card width token unless filling its grid cell', () => {
        const { container: sized } = render(<MediaCard {...defaults} size="lg" />);
        expect((sized.firstElementChild as HTMLElement).style.width).toContain('--vora-card-w-lg');

        const { container: dense } = render(<MediaCard {...defaults} size="xs" />);
        expect((dense.firstElementChild as HTMLElement).style.width).toContain('--vora-card-w-xs');

        const { container: filled } = render(<MediaCard {...defaults} fill />);
        expect((filled.firstElementChild as HTMLElement).style.width).toBe('100%');
    });

    // An episode looks the same wherever it is drawn — a rail card here, a row
    // in the season list — so the number chip has to come from the card itself
    // rather than from whatever the call site remembered to pass.
    describe('episode corner chip', () => {
        const episode = { type: 'Episode', title: 'Pilot', tvShowTitle: 'The Show', seasonNumber: 1, episodeNumber: 2 };

        it('labels an episode card with its number without being asked to', () => {
            render(<MediaCard item={episode} />);

            expect(screen.getByText('E2')).toBeInTheDocument();
        });

        it('folds the watched check into that chip instead of a second badge', () => {
            const { container } = render(<MediaCard item={episode} isPlayed />);

            // Scoped to the check's own path — the card also draws a
            // placeholder graphic when it has no artwork.
            const checks = container.querySelectorAll('path[d="M5 13l4 4L19 7"]');
            expect(checks).toHaveLength(1);
            expect(screen.getByText('E2').closest('span')!.contains(checks[0])).toBe(true);
        });

        it('gives a movie the standalone badge and no number', () => {
            render(<MediaCard item={{ type: 'Movie', title: 'Dune' }} isPlayed />);

            expect(screen.queryByText(/^E\d/)).toBeNull();
        });

        it('leaves an explicit badge in charge of the corner', () => {
            render(<MediaCard item={episode} isPlayed badge={<span>LIVE</span>} />);

            expect(screen.getByText('LIVE')).toBeInTheDocument();
            expect(screen.queryByText('E2')).toBeNull();
        });
    });

    it('draws the corner box at three quarters on a still, and in full on a poster', () => {
        const still = render(<MediaCard title="Pilot" shape="still" isPlayed />).container;
        const poster = render(<MediaCard title="Arrival" isPlayed />).container;
        const cornerOf = (container: HTMLElement) => container.querySelector('div[style*="container-type"]') as HTMLElement | null;

        expect(cornerOf(still)?.style.left).toBe('25%');
        expect(cornerOf(poster)).not.toBeNull();
        expect(cornerOf(poster)?.style.left).toBe('');
    });

    describe('a selectable card with its own play button', () => {
        it('selects on a click and plays only from its round button', () => {
            const onClick = vi.fn();
            const onPlay = vi.fn();
            render(<MediaCard title="Anjin" shape="still" onClick={onClick} onPlay={onPlay} playLabel="Play Anjin" />);

            fireEvent.click(screen.getByRole('button', { name: 'Play Anjin' }));
            expect(onPlay).toHaveBeenCalledTimes(1);
            expect(onClick).not.toHaveBeenCalled();

            fireEvent.click(screen.getByText('Anjin'));
            expect(onClick).toHaveBeenCalledTimes(1);
            expect(onPlay).toHaveBeenCalledTimes(1);
        });

        // Each media query about the device (hover: none, any-hover: none, and
        // "no input can hover") lit every play button on some computers with a
        // mouse, so the button answers only to this card being hovered, or to
        // the button itself having keyboard focus. Focus on the card, a click's
        // leftover focus, and a `group` around the card don't count.
        it('shows its play button only while the card is hovered or the button has keyboard focus', () => {
            const { container } = render(<MediaCard title="Anjin" onClick={vi.fn()} onPlay={vi.fn()} playLabel="Play Anjin" />);

            const card = container.querySelector('[role="button"]') as HTMLElement;
            const overlay = screen.getByRole('button', { name: 'Play Anjin' }).parentElement as HTMLElement;
            const showsWhen = overlay.className.split(/\s+/).filter(name => name.endsWith(':opacity-100'));

            expect(card.className.split(/\s+/)).toContain('group/card');
            expect(overlay.className).toContain('opacity-0');
            expect(showsWhen.sort()).toEqual(['group-hover/card:opacity-100', 'has-[:focus-visible]:opacity-100']);
        });

        // Tailwind 4 gates hover styles on `(hover: hover)`, which a browser
        // reporting a touch screen answers no even with a mouse: every hover
        // in the app, this button's included, was dead there.
        it('follows the pointer for hover, whatever the device reports', () => {
            expect(appCss).toContain('@custom-variant hover (&:hover);');
        });

        // The tile's focus ring goes round its picture, never round the picture
        // and the title together.
        it('marks its picture for the focus ring', () => {
            const { container } = render(<MediaCard title="Anjin" onClick={vi.fn()} />);
            const card = container.querySelector('[role="button"]') as HTMLElement;

            expect(card.className.split(/\s+/)).toContain('vora-media-card');
            expect((card.firstElementChild as HTMLElement).className.split(/\s+/)).toContain('vora-media-card-art');
            expect(tokensCss).toMatch(/\.vora-media-card:focus-visible\s*\{\s*outline:\s*none;/);
            expect(tokensCss).toMatch(/\.vora-media-card:focus-visible > \.vora-media-card-art\s*\{\s*outline:\s*2px solid/);
        });

        it('does not select when Enter is pressed on its play button', () => {
            const onClick = vi.fn();
            const onPlay = vi.fn();
            render(<MediaCard title="Anjin" onClick={onClick} onPlay={onPlay} playLabel="Play Anjin" />);

            fireEvent.keyDown(screen.getByRole('button', { name: 'Play Anjin' }), { key: 'Enter' });

            expect(onClick).not.toHaveBeenCalled();
        });

        // Its badges and play button are stacked with z-index; without its own
        // stacking context they rose above a menu opened from the hero above
        // the row.
        it('keeps its badges and play button stacked inside the card', () => {
            const { container } = render(<MediaCard title="Anjin" onClick={vi.fn()} onPlay={vi.fn()} />);

            const artwork = container.querySelector('[role="button"] > div');
            expect(artwork?.className).toContain('isolate');
        });

        it('marks the selected card as current', () => {
            const { rerender, container } = render(<MediaCard title="Anjin" onClick={vi.fn()} selected />);
            expect(container.querySelector('[role="button"]')).toHaveAttribute('aria-current', 'true');

            rerender(<MediaCard title="Anjin" onClick={vi.fn()} selected={false} />);
            expect(container.querySelector('[role="button"]')).not.toHaveAttribute('aria-current');
        });

        it('reports focus on the card itself, not on the play button inside it', () => {
            const onFocus = vi.fn();
            const { container } = render(<MediaCard title="Anjin" onClick={vi.fn()} onFocus={onFocus} onPlay={vi.fn()} playLabel="Play Anjin" />);

            screen.getByRole('button', { name: 'Play Anjin' }).focus();
            expect(onFocus).not.toHaveBeenCalled();

            container.querySelector<HTMLElement>('[role="button"]')?.focus();
            expect(onFocus).toHaveBeenCalledTimes(1);
        });
    });
});
