import { describe, it, expect, vi } from 'vitest';
import { act, createEvent, fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import MainLayoutSidebar from './MainLayoutSidebar';
import type { NavItem } from '../MainLayout';
import { PHONE_MEDIA_QUERY } from '../../hooks/useIsPhone';

const nav = (id: string, order: number): NavItem => ({ id, title: id[0].toUpperCase() + id.slice(1), path: `/${id}`, type: 'system', isPinned: true, order });
const items = [nav('music', 0), nav('movies', 1), nav('shows', 2)];

const renderEditor = (onMoveItem = vi.fn()) => {
    render(
        <MemoryRouter>
            <MainLayoutSidebar
                navItems={items}
                pinnedItems={items}
                isEditingNav
                onToggleEditNav={vi.fn()}
                onMoveItem={onMoveItem}
                onTogglePin={vi.fn()}
                collapsed={false}
                onToggleCollapsed={vi.fn()}
            />
        </MemoryRouter>,
    );
    return onMoveItem;
};

const renderSidebar = ({ collapsed, editing = false, onToggleCollapsed = vi.fn() }: { collapsed: boolean; editing?: boolean; onToggleCollapsed?: () => void }) => {
    const unpinned: NavItem = { ...nav('podcasts', 3), isPinned: false };
    render(
        <MemoryRouter>
            <MainLayoutSidebar
                navItems={[...items, unpinned]}
                pinnedItems={items}
                isEditingNav={editing}
                onToggleEditNav={vi.fn()}
                onMoveItem={vi.fn()}
                onTogglePin={vi.fn()}
                collapsed={collapsed}
                onToggleCollapsed={onToggleCollapsed}
            />
        </MemoryRouter>,
    );
    return { panel: screen.getByTestId('sidebar-panel'), onToggleCollapsed };
};

const renderInstalled = ({ collapsed, pinned = false, editing = false, onToggle = vi.fn() }: { collapsed: boolean; pinned?: boolean; editing?: boolean; onToggle?: () => void }) => {
    render(
        <MemoryRouter>
            <MainLayoutSidebar
                navItems={items}
                pinnedItems={items}
                isEditingNav={editing}
                onToggleEditNav={vi.fn()}
                onMoveItem={vi.fn()}
                onTogglePin={vi.fn()}
                collapsed={collapsed}
                onToggleCollapsed={vi.fn()}
                pin={{ pinned, onToggle }}
            />
        </MemoryRouter>,
    );
    const panel = screen.getByTestId('sidebar-panel');
    return { panel, slot: panel.parentElement as HTMLElement, onToggle };
};

const renderHiding = (editing = false) => {
    render(
        <MemoryRouter>
            <MainLayoutSidebar
                navItems={items}
                pinnedItems={items}
                isEditingNav={editing}
                onToggleEditNav={vi.fn()}
                onMoveItem={vi.fn()}
                onTogglePin={vi.fn()}
                collapsed
                autoHide
                onToggleCollapsed={vi.fn()}
            />
            <button type="button">On the page</button>
        </MemoryRouter>,
    );
    const panel = screen.getByTestId('sidebar-panel');
    return { panel, isOut: () => !panel.className.includes('md:invisible') };
};

describe('a menu that hides itself', () => {
    it('comes out for the mouse at the edge and goes when it leaves', () => {
        const { panel, isOut } = renderHiding();
        expect(isOut()).toBe(false);

        fireEvent.pointerEnter(panel.parentElement!, { pointerType: 'mouse' });
        expect(isOut()).toBe(true);
        expect(panel.className).not.toContain('md:w-[4.5rem]');

        fireEvent.pointerLeave(panel.parentElement!);
        expect(isOut()).toBe(false);
    });

    it('comes out from its button with the focus in it, and goes when the focus leaves', () => {
        const { panel, isOut } = renderHiding();

        fireEvent.click(screen.getByRole('button', { name: 'Show menu' }));
        expect(isOut()).toBe(true);
        expect(panel.contains(document.activeElement)).toBe(true);

        act(() => screen.getByRole('button', { name: 'On the page' }).focus());
        expect(isOut()).toBe(false);
    });

    it('goes back on Escape, to its button', () => {
        const { isOut } = renderHiding();
        fireEvent.click(screen.getByRole('button', { name: 'Show menu' }));

        fireEvent.keyDown(document.activeElement!, { key: 'Escape' });

        expect(isOut()).toBe(false);
        expect(document.activeElement).toBe(screen.getByRole('button', { name: 'Show menu' }));
    });

    it('goes once a page is picked', () => {
        const { isOut } = renderHiding();
        fireEvent.click(screen.getByRole('button', { name: 'Show menu' }));

        fireEvent.click(screen.getByRole('link', { name: 'Movies' }));

        expect(isOut()).toBe(false);
    });

    it('stays in its place while it is edited', () => {
        expect(renderHiding(true).isOut()).toBe(true);
        expect(screen.queryByRole('button', { name: 'Show menu' })).toBeNull();
    });
});

describe('a menu that shrinks to its icons', () => {
    const renderShrinking = (props: { iconsOnly?: boolean; pin?: { pinned: boolean; onToggle: () => void } } = {}) => {
        render(
            <MemoryRouter>
                <MainLayoutSidebar
                    navItems={items}
                    pinnedItems={items}
                    isEditingNav={false}
                    onToggleEditNav={vi.fn()}
                    onMoveItem={vi.fn()}
                    onTogglePin={vi.fn()}
                    collapsed={false}
                    autoCollapse
                    onToggleCollapsed={vi.fn()}
                    {...props}
                />
                <button type="button">On the page</button>
            </MemoryRouter>,
        );
        const panel = screen.getByTestId('sidebar-panel');
        return { panel, isFolded: () => panel.className.includes('md:w-[4.5rem]') };
    };

    it('opens over the page for the mouse and shrinks when it leaves', () => {
        const { panel, isFolded } = renderShrinking();
        expect(isFolded()).toBe(true);

        fireEvent.pointerEnter(panel.parentElement!, { pointerType: 'mouse' });
        expect(isFolded()).toBe(false);
        expect(panel.className).toContain('md:absolute');

        fireEvent.pointerLeave(panel.parentElement!);
        expect(isFolded()).toBe(true);
    });

    it('has no button to open or fold it, shrunk or open', () => {
        const { panel, isFolded } = renderShrinking();
        expect(screen.queryByRole('button', { name: /sidebar/ })).toBeNull();

        fireEvent.pointerEnter(panel.parentElement!, { pointerType: 'mouse' });
        expect(isFolded()).toBe(false);
        expect(screen.queryByRole('button', { name: /sidebar/ })).toBeNull();
    });

    it('opens on the first tap without leaving the page, and shrinks on a tap elsewhere', () => {
        const { panel, isFolded } = renderShrinking();
        const home = screen.getByRole('link', { name: 'Home' });

        fireEvent.pointerDown(home, { pointerType: 'touch' });
        expect(fireEvent.click(home)).toBe(false);
        expect(isFolded()).toBe(false);
        expect(panel.contains(document.activeElement)).toBe(true);

        fireEvent.pointerDown(screen.getByRole('button', { name: 'On the page' }), { pointerType: 'touch' });
        expect(isFolded()).toBe(true);
    });

    it('follows a link on the first tap in the drawer of a phone', () => {
        vi.stubGlobal('matchMedia', (query: string) => ({ matches: query === PHONE_MEDIA_QUERY, media: query, addEventListener: vi.fn(), removeEventListener: vi.fn() }));
        renderShrinking();
        const reached = vi.fn();
        const home = screen.getByRole('link', { name: 'Home' });
        home.addEventListener('click', reached);

        fireEvent.pointerDown(home, { pointerType: 'touch' });
        fireEvent.click(home);
        expect(reached).toHaveBeenCalledTimes(1);
        vi.unstubAllGlobals();
    });

    it('follows a link on the first click of a mouse', () => {
        renderShrinking();
        const reached = vi.fn();
        const home = screen.getByRole('link', { name: 'Home' });
        home.addEventListener('click', reached);

        fireEvent.pointerDown(home, { pointerType: 'mouse' });
        fireEvent.click(home);
        expect(reached).toHaveBeenCalledTimes(1);
    });

    it('cannot be pinned open in an installed app', () => {
        const { isFolded } = renderShrinking({ pin: { pinned: true, onToggle: vi.fn() } });
        expect(isFolded()).toBe(true);
        expect(screen.queryByRole('button', { name: 'Pin sidebar' })).toBeNull();
    });

    it('never opens when the template keeps it to icons only', () => {
        const { panel, isFolded } = renderShrinking({ iconsOnly: true });
        fireEvent.pointerEnter(panel.parentElement!, { pointerType: 'mouse' });
        expect(isFolded()).toBe(true);
    });
});

const dataTransfer = () => ({ setData: vi.fn(), effectAllowed: '', dropEffect: '' });

// jsdom's drag events carry no pointer position and rows have no size, so give
// the row a 40px box and the event a clientY inside its upper or lower half.
const dragOverHalf = (row: HTMLElement, half: 'upper' | 'lower') => {
    row.getBoundingClientRect = () => ({ top: 0, height: 40, bottom: 40, left: 0, right: 200, width: 200, x: 0, y: 0, toJSON: () => ({}) });
    const event = createEvent.dragOver(row, { dataTransfer: dataTransfer() });
    Object.defineProperty(event, 'clientY', { value: half === 'upper' ? 10 : 30 });
    fireEvent(row, event);
};

describe('Edit Navigation', () => {
    it('has no up/down buttons, only drag handles', () => {
        renderEditor();

        expect(screen.getAllByRole('button', { name: /^Move / })).toHaveLength(3);
        expect(screen.getByText('Drag to reorder. Pin to show in the sidebar.')).toBeInTheDocument();
    });

    it('drops a dragged row below the row when released on its lower half', () => {
        const onMoveItem = renderEditor();
        const shows = screen.getByTestId('nav-row-shows');

        fireEvent.dragStart(screen.getByTestId('nav-row-music'), { dataTransfer: dataTransfer() });
        dragOverHalf(shows, 'lower');
        fireEvent.drop(shows, { dataTransfer: dataTransfer() });

        expect(onMoveItem).toHaveBeenCalledWith(0, 2);
    });

    it('drops a dragged row above the row when released on its upper half', () => {
        const onMoveItem = renderEditor();
        const shows = screen.getByTestId('nav-row-shows');

        fireEvent.dragStart(screen.getByTestId('nav-row-music'), { dataTransfer: dataTransfer() });
        dragOverHalf(shows, 'upper');
        fireEvent.drop(shows, { dataTransfer: dataTransfer() });

        expect(onMoveItem).toHaveBeenCalledWith(0, 1);
    });

    it('does nothing when a row is dropped back where it started', () => {
        const onMoveItem = renderEditor();
        const movies = screen.getByTestId('nav-row-movies');

        fireEvent.dragStart(movies, { dataTransfer: dataTransfer() });
        dragOverHalf(movies, 'lower');
        fireEvent.drop(movies, { dataTransfer: dataTransfer() });

        expect(onMoveItem).not.toHaveBeenCalled();
    });

    it('moves with the arrow keys on the handle, and not past either end', () => {
        const onMoveItem = renderEditor();

        fireEvent.keyDown(screen.getByRole('button', { name: /^Move Movies/ }), { key: 'ArrowUp' });
        fireEvent.keyDown(screen.getByRole('button', { name: /^Move Shows/ }), { key: 'ArrowDown' });

        expect(onMoveItem).toHaveBeenCalledTimes(1);
        expect(onMoveItem).toHaveBeenCalledWith(1, 0);
    });
});

describe('Unpinned entries', () => {
    it('are not drawn in the sidebar, and there is no More section to open', () => {
        renderSidebar({ collapsed: false });

        expect(screen.queryByRole('link', { name: 'Podcasts' })).toBeNull();
        expect(screen.queryByRole('button', { name: 'More' })).toBeNull();
        expect(screen.getByRole('link', { name: 'Shows' })).toBeInTheDocument();
    });

    it('are still listed in Edit Navigation so they can be pinned again', () => {
        renderSidebar({ collapsed: false, editing: true });

        expect(screen.getByTestId('nav-row-podcasts')).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Pin' })).toBeInTheDocument();
    });
});

describe('Collapsing the sidebar', () => {
    it('folds to its icons from tablet width up, keeping every link named and titled', () => {
        const { panel } = renderSidebar({ collapsed: true });

        expect(panel.className).toContain('md:w-[4.5rem]');
        for (const name of ['Home', 'Music', 'Movies', 'Shows']) {
            const link = screen.getByRole('link', { name });
            expect(link).toHaveAttribute('title', name);
            expect(link.querySelector('.md\\:opacity-0')).not.toBeNull();
        }
        expect(screen.getByRole('button', { name: 'Edit Navigation' })).toHaveAttribute('title', 'Edit Navigation');
        expect(screen.getByRole('button', { name: 'Expand sidebar' })).toHaveAttribute('aria-expanded', 'false');
    });

    it('shows the full sidebar with labels and no tooltips when expanded', () => {
        const { panel } = renderSidebar({ collapsed: false });

        expect(panel.className).not.toContain('md:w-[4.5rem]');
        expect(screen.getByRole('link', { name: 'Home' })).not.toHaveAttribute('title');
        expect(screen.getByRole('button', { name: 'Collapse sidebar' })).toHaveAttribute('aria-expanded', 'true');
    });

    it('collapses and expands from its button, which a phone never shows', () => {
        const { onToggleCollapsed } = renderSidebar({ collapsed: false });
        const toggle = screen.getByRole('button', { name: 'Collapse sidebar' });

        fireEvent.click(toggle);

        expect(onToggleCollapsed).toHaveBeenCalledTimes(1);
        expect(toggle.className).toContain('max-md:hidden');
    });

    it('opens Edit Navigation at full width even while folded', () => {
        const { panel } = renderSidebar({ collapsed: true, editing: true });

        expect(panel.className).not.toContain('md:w-[4.5rem]');
        expect(screen.queryByRole('button', { name: 'Expand sidebar' })).toBeNull();
        expect(screen.getByText('Manage sidebar')).toBeInTheDocument();
    });
});

describe('Folding away on its own, in an installed app', () => {
    it('draws no pin in a browser tab, where only the fold button is offered', () => {
        renderSidebar({ collapsed: false });

        expect(screen.queryByRole('button', { name: 'Pin sidebar' })).toBeNull();
        expect(screen.getByRole('button', { name: 'Collapse sidebar' })).toBeInTheDocument();
    });

    it('offers the pin instead of the fold button while it folds itself', () => {
        const { onToggle } = renderInstalled({ collapsed: false });

        const pin = screen.getByRole('button', { name: 'Pin sidebar' });
        expect(pin).toHaveAttribute('aria-pressed', 'false');
        expect(pin.className).toContain('max-md:hidden');
        expect(screen.queryByRole('button', { name: 'Collapse sidebar' })).toBeNull();
        expect(screen.queryByRole('button', { name: 'Expand sidebar' })).toBeNull();

        fireEvent.click(pin);

        expect(onToggle).toHaveBeenCalledTimes(1);
    });

    it('brings the fold button back once pinned, and the pin shows as pressed', () => {
        const { panel, slot } = renderInstalled({ collapsed: false, pinned: true });

        expect(screen.getByRole('button', { name: 'Pin sidebar' })).toHaveAttribute('aria-pressed', 'true');
        expect(screen.getByRole('button', { name: 'Collapse sidebar' })).toBeInTheDocument();
        expect(slot.className).toBe('contents');
        expect(panel.className).not.toContain('md:absolute');
    });

    it('stays as the viewer folded it while pinned', () => {
        const { panel } = renderInstalled({ collapsed: true, pinned: true });

        fireEvent.pointerEnter(panel.parentElement as HTMLElement);

        expect(panel.className).toContain('md:w-[4.5rem]');
        expect(screen.getByRole('link', { name: 'Home' })).toHaveAttribute('title', 'Home');
    });

    it('is a rail that holds only its icons, keeping the room of the rail beside the page', () => {
        const { panel, slot } = renderInstalled({ collapsed: true });

        expect(slot.className).toContain('md:w-[4.5rem]');
        expect(panel.className).toContain('md:w-[4.5rem]');
        expect(panel.className).toContain('md:absolute');
        expect(screen.getByRole('link', { name: 'Music' })).toHaveAttribute('title', 'Music');
    });

    it('opens over the page under a mouse and folds back when it leaves', () => {
        const { panel, slot } = renderInstalled({ collapsed: true });

        fireEvent.pointerEnter(slot);

        expect(panel.className).not.toContain('md:w-[4.5rem]');
        expect(panel.className).toContain('md:shadow-[var(--vora-shadow-overlay)]');
        expect(slot.className).toContain('md:w-[4.5rem]');
        expect(slot.className).toContain('md:z-[101]');
        expect(screen.getByRole('link', { name: 'Music' })).not.toHaveAttribute('title');

        fireEvent.pointerLeave(slot);

        expect(panel.className).toContain('md:w-[4.5rem]');
        expect(panel.className).not.toContain('md:shadow-');
    });

    it('does not open for a touch, which would leave it stuck open', () => {
        const { panel, slot } = renderInstalled({ collapsed: true });

        fireEvent(slot, createEvent.pointerEnter(slot, { pointerType: 'touch' }));

        expect(panel.className).toContain('md:w-[4.5rem]');
    });

    it('opens for a keyboard moving into it and folds back when focus leaves', () => {
        const { panel } = renderInstalled({ collapsed: true });
        const music = screen.getByRole('link', { name: 'Music' });
        // jsdom never matches :focus-visible; a browser does after a key press.
        const matches = music.matches.bind(music);
        vi.spyOn(music, 'matches').mockImplementation(selector => selector === ':focus-visible' || matches(selector));

        act(() => music.focus());

        expect(panel.className).not.toContain('md:w-[4.5rem]');

        act(() => music.blur());

        expect(panel.className).toContain('md:w-[4.5rem]');
    });

    it('is full width on Home, with the room of the full sidebar', () => {
        const { panel, slot } = renderInstalled({ collapsed: false });

        expect(slot.className).toContain('md:w-64');
        expect(panel.className).not.toContain('md:w-[4.5rem]');
    });

    it('opens Edit Navigation at full width, and holds the room for it', () => {
        const { panel, slot } = renderInstalled({ collapsed: true, editing: true });

        expect(panel.className).not.toContain('md:w-[4.5rem]');
        expect(slot.className).toContain('md:w-64');
        expect(screen.queryByRole('button', { name: 'Pin sidebar' })).toBeNull();
    });

    it('fills with the accent on focus instead of drawing a ring', () => {
        renderInstalled({ collapsed: false });

        const classes = screen.getByRole('button', { name: 'Pin sidebar' }).className;

        expect(classes).toContain('vora-focus-fill');
    });
});

describe('a template with an icons-only menu', () => {
    const renderIconsOnly = (editing = false) => {
        render(
            <MemoryRouter>
                <MainLayoutSidebar
                    navItems={items}
                    pinnedItems={items}
                    isEditingNav={editing}
                    onToggleEditNav={vi.fn()}
                    onMoveItem={vi.fn()}
                    onTogglePin={vi.fn()}
                    collapsed={false}
                    iconsOnly
                    onToggleCollapsed={vi.fn()}
                    pin={{ pinned: false, onToggle: vi.fn() }}
                />
            </MemoryRouter>,
        );
        return screen.getByTestId('sidebar-panel');
    };

    it('stays folded, with nothing to open it', () => {
        const panel = renderIconsOnly();
        fireEvent.pointerEnter(panel, { pointerType: 'mouse' });
        expect(panel.className).toContain('md:w-[4.5rem]');
        expect(screen.queryByRole('button', { name: /sidebar/i })).toBeNull();
    });

    it('names the entry under the mouse until it leaves', () => {
        const panel = renderIconsOnly();
        fireEvent.pointerOver(screen.getByRole('link', { name: 'Movies' }), { pointerType: 'mouse' });
        expect(document.querySelector('[data-vora-portal]')?.textContent).toBe('Movies');
        fireEvent.pointerLeave(panel);
        expect(document.querySelector('[data-vora-portal]')).toBeNull();
    });

    it('opens at full width for Edit Navigation', () => {
        expect(renderIconsOnly(true).className).not.toContain('md:w-[4.5rem]');
    });
});

describe('MainLayoutSidebar with downloads', () => {
    const show = (downloadsOnly: boolean) => render(
        <MemoryRouter>
            <MainLayoutSidebar
                navItems={items}
                pinnedItems={downloadsOnly ? [] : items}
                isEditingNav={false}
                onToggleEditNav={vi.fn()}
                onMoveItem={vi.fn()}
                onTogglePin={vi.fn()}
                collapsed={false}
                onToggleCollapsed={vi.fn()}
                downloads={{ path: '/downloads', count: 2 }}
                downloadsOnly={downloadsOnly}
            />
        </MemoryRouter>,
    );

    it('lists Downloads after the libraries with how many are on their way', () => {
        show(false);

        expect(screen.getAllByRole('link').at(-1)?.textContent).toContain('Downloads');
        expect(screen.getByLabelText('2 downloading').textContent).toBe('2');
    });

    it('shows nothing else without the server', () => {
        show(true);

        expect(screen.getAllByRole('link').filter(link => link.hasAttribute('data-nav-name')).map(link => link.getAttribute('data-nav-name'))).toEqual(['Downloads']);
        expect(screen.queryByText('Home')).toBeNull();
        expect(screen.queryByText('Edit Navigation')).toBeNull();
    });
});

describe('The name of a library', () => {
    const library = (serverId: string, serverName: string, title = 'Movies'): NavItem => ({ id: `${serverId}-${title}`, serverId, serverName, title, path: `/server/${serverId}/library/${title}`, type: 'library', mediaType: 'Movie', isPinned: true, order: 1 });
    const renderLibraries = (libraries: NavItem[]) => render(
        <MemoryRouter>
            <MainLayoutSidebar navItems={libraries} pinnedItems={libraries} isEditingNav={false} onToggleEditNav={vi.fn()} onMoveItem={vi.fn()} onTogglePin={vi.fn()} collapsed={false} onToggleCollapsed={vi.fn()} />
        </MemoryRouter>,
    );

    it('leaves the server out', () => {
        renderLibraries([library('a', 'Den'), library('b', 'Attic', 'Shows')]);
        expect(screen.getByRole('link', { name: 'Movies' })).toBeInTheDocument();
        expect(screen.queryByText(/Den|Attic/)).toBeNull();
    });

    it('has the server beside it where another server has a library of that name', () => {
        renderLibraries([library('a', 'Den'), library('b', 'Attic', 'movies'), library('b', 'Attic', 'Shows')]);
        expect(screen.getByRole('link', { name: 'Movies · Den' })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'movies · Attic' })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Shows' })).toBeInTheDocument();
    });
});

it('keeps the top of an installed app\'s menu as tall while it peeks', () => {
    const { panel, slot } = renderInstalled({ collapsed: true });
    const top = panel.firstElementChild!;
    const folded = top.className;

    fireEvent.pointerEnter(slot, { pointerType: 'mouse' });

    expect(panel.className).not.toContain('md:w-[4.5rem]');
    expect(top.className).toBe(folded);
});
