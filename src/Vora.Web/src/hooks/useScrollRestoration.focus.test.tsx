import { describe, it, expect, beforeEach } from 'vitest';
import { useCallback, useState } from 'react';
import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useLocation, useNavigate } from 'react-router-dom';
import { forgetScrollPositions, useScrollRestoration } from './useScrollRestoration';

const VIEWPORT = 800;
const page = { height: 6000, top: 0 };
const rowScroll = new Map<string, number>();

function fakeMain(element: HTMLElement) {
    Object.defineProperty(element, 'clientHeight', { configurable: true, get: () => VIEWPORT });
    Object.defineProperty(element, 'scrollHeight', { configurable: true, get: () => page.height });
    Object.defineProperty(element, 'scrollTop', {
        configurable: true,
        get: () => page.top,
        set: (value: number) => { page.top = Math.max(0, Math.min(value, page.height - VIEWPORT)); },
    });
}

function fakeRow(element: HTMLElement | null, key: string) {
    if (!element) return;
    Object.defineProperty(element, 'clientWidth', { configurable: true, get: () => 1000 });
    Object.defineProperty(element, 'scrollWidth', { configurable: true, get: () => 4000 });
    Object.defineProperty(element, 'scrollLeft', {
        configurable: true,
        get: () => rowScroll.get(key) ?? 0,
        set: (value: number) => { rowScroll.set(key, value); },
    });
}

interface Row { key: string; ids: string[] }

let homeRows: Row[] = [];
let homeLoaded = true;

function Home() {
    const navigate = useNavigate();
    if (!homeLoaded) return <p>Loading</p>;
    return (
        <>
            {homeRows.map(row => (
                <div key={row.key} data-nav-row={row.key} ref={el => fakeRow(el, row.key)}>
                    {row.ids.map(id => (
                        <div
                            key={id}
                            role="button"
                            tabIndex={0}
                            data-nav-id={id}
                            aria-label={`${row.key}:${id}`}
                            onClick={() => navigate(`/media/${id}`)}
                        />
                    ))}
                </div>
            ))}
        </>
    );
}

function Page() {
    const location = useLocation();
    return location.pathname === '/' ? <Home /> : <p>Details {location.pathname}</p>;
}

function Shell() {
    const scrollRef = useScrollRestoration();
    const navigate = useNavigate();
    const [, rerender] = useState(0);
    const mainRef = useCallback((node: HTMLElement | null) => {
        if (node) fakeMain(node);
        scrollRef(node);
    }, [scrollRef]);
    return (
        <>
            <button type="button" onClick={() => navigate(-1)}>Back</button>
            <button type="button" onClick={() => navigate('/music', { state: { musicNav: { view: 'artist', id: 'a1' } } })}>Artist</button>
            <button type="button" onClick={() => rerender(n => n + 1)}>Refresh</button>
            <main data-testid="main" ref={mainRef}><Page /></main>
        </>
    );
}

function tile(row: string, id: string) {
    return screen.getByRole('button', { name: `${row}:${id}` });
}

describe('useScrollRestoration: returning to the tile', () => {
    beforeEach(() => {
        forgetScrollPositions();
        rowScroll.clear();
        page.height = 6000;
        page.top = 0;
        homeLoaded = true;
        homeRows = [
            { key: 'Continue Watching', ids: ['a', 'b', 'c'] },
            { key: 'Recently Added', ids: ['d', 'c', 'e', 'f'] },
            { key: 'Movies', ids: ['g', 'h', 'i', 'j'] },
            { key: 'Shows', ids: ['k', 'l', 'm', 'n'] },
        ];
    });

    it('focuses the card it was opened from, in the same row, with the row and page scrolled back', async () => {
        render(<MemoryRouter initialEntries={['/']}><Shell /></MemoryRouter>);
        const main = screen.getByTestId('main');

        page.top = 1800;
        fireEvent.scroll(main);
        const row = main.querySelector<HTMLElement>('[data-nav-row="Shows"]');
        if (!row) throw new Error('row missing');
        row.scrollLeft = 640;
        fireEvent.scroll(row);
        tile('Shows', 'm').focus();
        fireEvent.click(tile('Shows', 'm'));

        expect(screen.getByText('Details /media/m')).toBeTruthy();
        expect(page.top).toBe(0);

        fireEvent.click(screen.getByRole('button', { name: 'Back' }));

        await waitFor(() => expect(document.activeElement).toBe(tile('Shows', 'm')));
        expect(page.top).toBe(1800);
        expect(rowScroll.get('Shows')).toBe(640);
    });

    it('picks the row it was opened from when the same title is in two rows', async () => {
        render(<MemoryRouter initialEntries={['/']}><Shell /></MemoryRouter>);

        tile('Recently Added', 'c').focus();
        fireEvent.click(tile('Recently Added', 'c'));
        fireEvent.click(screen.getByRole('button', { name: 'Back' }));

        await waitFor(() => expect(document.activeElement).toBe(tile('Recently Added', 'c')));
    });

    it('waits for the page to load before focusing the card', async () => {
        render(<MemoryRouter initialEntries={['/']}><Shell /></MemoryRouter>);

        tile('Movies', 'i').focus();
        fireEvent.click(tile('Movies', 'i'));
        homeLoaded = false;
        fireEvent.click(screen.getByRole('button', { name: 'Back' }));
        expect(screen.getByText('Loading')).toBeTruthy();

        homeLoaded = true;
        act(() => { fireEvent.click(screen.getByRole('button', { name: 'Refresh' })); });

        await waitFor(() => expect(document.activeElement).toBe(tile('Movies', 'i')));
    });

    it('lands on the card now in its place when the title has left its row', async () => {
        render(<MemoryRouter initialEntries={['/']}><Shell /></MemoryRouter>);

        tile('Continue Watching', 'b').focus();
        fireEvent.click(tile('Continue Watching', 'b'));
        homeRows = [{ key: 'Continue Watching', ids: ['a', 'c'] }, ...homeRows.slice(1)];
        fireEvent.click(screen.getByRole('button', { name: 'Back' }));

        await waitFor(() => expect(document.activeElement).toBe(tile('Continue Watching', 'c')));
    });

    it('opens a view pushed on the same path at the top', () => {
        render(<MemoryRouter initialEntries={['/music']}><Shell /></MemoryRouter>);
        const main = screen.getByTestId('main');
        page.top = 2200;
        fireEvent.scroll(main);

        fireEvent.click(screen.getByRole('button', { name: 'Artist' }));

        expect(page.top).toBe(0);
    });
});
