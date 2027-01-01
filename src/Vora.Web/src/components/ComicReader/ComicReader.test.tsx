import { act, fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import ComicReader from './ComicReader';
import { SETTINGS_KEY } from './comicReaderSettings';
import { madeUpPages } from './madeUpPages';

const onProgress = vi.fn();
const onClose = vi.fn();
const onRead = vi.fn();
const onPageFailed = vi.fn();
const next = { title: 'Harbor Lights 2', onRead };

function screenOf(width: number, height: number) {
    vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(width);
    vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(height);
}

const settings = (change: object) => localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true, ...change }));
const shown = () => screen.queryAllByAltText(/^Page \d+$/).map(image => image.getAttribute('alt'));
const press = (key: string, more: object = {}) => fireEvent.keyDown(document.activeElement ?? document.body, { key, ...more });
const view = (container: HTMLElement) => container.querySelector('[data-comic-view]') as HTMLElement;

function open(props: Partial<Parameters<typeof ComicReader>[0]> = {}) {
    return render(<ComicReader title="Harbor Lights 1" pages={madeUpPages(6)} onProgress={onProgress} onClose={onClose} {...props} />);
}

beforeEach(() => {
    localStorage.clear();
    settings({});
    screenOf(1440, 900);
    HTMLElement.prototype.scrollBy = vi.fn() as typeof HTMLElement.prototype.scrollBy;
});

afterEach(() => {
    vi.useRealTimers();
    vi.restoreAllMocks();
    vi.clearAllMocks();
});

describe('turning pages', () => {
    it('opens where the reader left off and reports each page', () => {
        open({ startPage: 2 });
        expect(shown()).toEqual(['Page 3']);
        expect(onProgress).toHaveBeenLastCalledWith(2, 0.5);
        press('ArrowRight');
        expect(shown()).toEqual(['Page 4']);
        expect(onProgress).toHaveBeenLastCalledWith(3, 4 / 6);
        press('ArrowLeft');
        press('PageUp');
        expect(shown()).toEqual(['Page 2']);
        press('End');
        expect(onProgress).toHaveBeenLastCalledWith(5, 1);
        press('Home');
        expect(shown()).toEqual(['Page 1']);
    });

    it('turns by the edges and shows the controls from the middle', () => {
        vi.useFakeTimers();
        const { container } = open();
        fireEvent.click(view(container), { clientX: 1400, clientY: 400 });
        expect(shown()).toEqual(['Page 2']);
        expect(container.querySelector('header')).toHaveAttribute('inert');
        fireEvent.click(view(container), { clientX: 20, clientY: 400 });
        expect(shown()).toEqual(['Page 1']);
        fireEvent.click(view(container), { clientX: 700, clientY: 400 });
        act(() => { vi.advanceTimersByTime(300); });
        expect(container.querySelector('header')).not.toHaveAttribute('inert');
    });

    it('swaps sides for right to left', () => {
        open({ rightToLeft: true });
        press('ArrowLeft');
        expect(shown()).toEqual(['Page 2']);
        press('ArrowRight');
        expect(shown()).toEqual(['Page 1']);
        press(' ');
        expect(shown()).toEqual(['Page 2']);
    });

    it('turns with a swipe, but not with a scroll or a swipe on a zoomed page', () => {
        const { container } = open();
        const swipe = (from: [number, number], to: [number, number]) => {
            fireEvent.touchStart(view(container), { touches: [{ clientX: from[0], clientY: from[1] }] });
            fireEvent.touchEnd(view(container), { touches: [], changedTouches: [{ clientX: to[0], clientY: to[1] }] });
        };
        swipe([300, 300], [100, 320]);
        expect(shown()).toEqual(['Page 2']);
        swipe([300, 300], [240, 600]);
        expect(shown()).toEqual(['Page 2']);
        press('+');
        swipe([300, 300], [100, 320]);
        expect(shown()).toEqual(['Page 2']);
    });

    it('jumps from the page strip', () => {
        open();
        const strip = screen.getByRole('group', { name: 'Pages' });
        fireEvent.click(within(strip).getByRole('button', { name: 'Go to page 5' }));
        expect(shown()).toEqual(['Page 5']);
        expect(within(strip).getByRole('button', { name: 'Go to page 5' })).toHaveAttribute('aria-current', 'page');
    });

    it('fetches the next three pages ahead', () => {
        const fetched: string[] = [];
        vi.stubGlobal('Image', class { set src(address: string) { fetched.push(address); } });
        open();
        expect(fetched).toEqual([1, 2, 3].map(at => `/made-up/${at}.jpg`));
        press('ArrowRight');
        expect(fetched.slice(3)).toEqual(['/made-up/4.jpg', '/made-up/0.jpg']);
        vi.unstubAllGlobals();
    });
});

describe('the end', () => {
    it('offers the next issue and the way back', () => {
        open({ startPage: 5, next });
        press('ArrowRight');
        expect(shown()).toEqual([]);
        fireEvent.click(screen.getByRole('button', { name: 'Back to the last page' }));
        expect(shown()).toEqual(['Page 6']);
        press('ArrowRight');
        press('ArrowRight');
        expect(screen.getByText('Harbor Lights 2')).toBeInTheDocument();
        expect(onRead).not.toHaveBeenCalled();
        fireEvent.click(screen.getByRole('button', { name: 'Read next issue' }));
        expect(onRead).toHaveBeenCalledOnce();
    });

    it('has no next issue when there is none', () => {
        open({ startPage: 5 });
        press('ArrowRight');
        expect(screen.queryByRole('button', { name: 'Read next issue' })).toBeNull();
    });
});

describe('views', () => {
    it('shows two pages on a wide screen, in reading order', () => {
        settings({ view: 'spreads' });
        open({ startPage: 2 });
        expect(shown()).toEqual(['Page 2', 'Page 3']);
        expect(onProgress).toHaveBeenLastCalledWith(2, 0.5);
        press('ArrowRight');
        expect(shown()).toEqual(['Page 4', 'Page 5']);
    });

    it('puts the first page on the right for right to left', () => {
        settings({ view: 'spreads' });
        open({ startPage: 1, rightToLeft: true });
        expect(shown()).toEqual(['Page 3', 'Page 2']);
    });

    it('shows one page on an upright screen', () => {
        screenOf(390, 844);
        settings({ view: 'spreads' });
        open({ startPage: 1 });
        expect(shown()).toEqual(['Page 2']);
    });

    it('loads only the webtoon pages near the screen', () => {
        settings({ view: 'webtoon' });
        const { container } = open({ pages: madeUpPages(30), startPage: 10 });
        expect(shown()).toEqual(['Page 9', 'Page 10', 'Page 11', 'Page 12', 'Page 13', 'Page 14']);
        view(container).scrollTop = 1200 * 20;
        fireEvent.scroll(view(container));
        expect(onProgress).toHaveBeenLastCalledWith(20, 20 / 30);
        expect(screen.getByRole('status')).toHaveTextContent('Page 21 of 30');
    });

    it('never reports less than the saved place while a webtoon opens', () => {
        settings({ view: 'webtoon' });
        open({ pages: madeUpPages(30), startPage: 10 });
        expect(onProgress.mock.calls).toEqual([[10, 10 / 30]]);
    });

    it('keeps the page and the choices when the view changes', () => {
        open({ startPage: 3 });
        fireEvent.click(screen.getByRole('button', { name: 'View options' }));
        fireEvent.click(screen.getByRole('button', { name: 'Width' }));
        fireEvent.click(screen.getByRole('button', { name: 'Two pages' }));
        expect(shown()).toEqual(['Page 4', 'Page 5']);
        expect(JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? '')).toMatchObject({ view: 'spreads', fit: 'width', wholePageFirst: true, tipsSeen: true });
    });

    it('keeps the view of a strip comic apart from the others', () => {
        const onOwnView = vi.fn();
        open({ ownView: 'webtoon', onOwnView });
        fireEvent.click(screen.getByRole('button', { name: 'View options' }));
        fireEvent.click(screen.getByRole('button', { name: 'Two pages' }));
        fireEvent.click(screen.getByRole('button', { name: 'Width' }));
        expect(onOwnView.mock.calls).toEqual([['spreads']]);
        expect(JSON.parse(localStorage.getItem(SETTINGS_KEY) ?? '')).toMatchObject({ view: 'single', fit: 'width' });
    });

    it('opens with its usual choices when the saved ones cannot be read', () => {
        localStorage.setItem(SETTINGS_KEY, '{"view":"cube","fit":3');
        open();
        expect(shown()).toEqual(['Page 1']);
    });
});

describe('zoom', () => {
    it('zooms with the wheel, the keys and a double tap', () => {
        const { container } = open();
        const pageWidth = () => screen.getByAltText('Page 1').parentElement?.style.width;
        expect(pageWidth()).toBe('600px');
        fireEvent.wheel(view(container), { deltaY: -100 });
        expect(parseFloat(pageWidth() ?? '')).toBeGreaterThan(600);
        press('0');
        expect(pageWidth()).toBe('600px');
        fireEvent.click(view(container), { clientX: 700, clientY: 400 });
        fireEvent.click(view(container), { clientX: 700, clientY: 400 });
        expect(pageWidth()).toBe('1500px');
    });

    it('zooms with two fingers', () => {
        const { container } = open();
        fireEvent.touchStart(view(container), { touches: [{ clientX: 600, clientY: 400 }, { clientX: 700, clientY: 400 }] });
        fireEvent.touchMove(view(container), { touches: [{ clientX: 550, clientY: 400 }, { clientX: 750, clientY: 400 }] });
        fireEvent.touchEnd(view(container), { touches: [], changedTouches: [{ clientX: 550, clientY: 400 }] });
        expect(screen.getByAltText('Page 1').parentElement?.style.width).toBe('1200px');
        expect(shown()).toEqual(['Page 1']);
    });

    it('leaves the wheel to scroll a page taller than the screen', () => {
        settings({ fit: 'width' });
        const { container } = open();
        const plain = new WheelEvent('wheel', { deltaY: 100, cancelable: true, bubbles: true });
        act(() => { view(container).dispatchEvent(plain); });
        expect(plain.defaultPrevented).toBe(false);
        const withCtrl = new WheelEvent('wheel', { deltaY: -100, ctrlKey: true, cancelable: true, bubbles: true });
        act(() => { view(container).dispatchEvent(withCtrl); });
        expect(withCtrl.defaultPrevented).toBe(true);
    });

    it('starts the next page unzoomed', () => {
        open();
        press('+');
        press('ArrowRight');
        expect(screen.getByAltText('Page 2').parentElement?.style.width).toBe('600px');
    });
});

describe('controls', () => {
    it('hides them while reading and brings them back with the mouse or Tab', () => {
        vi.useFakeTimers();
        const { container } = open();
        const header = container.querySelector('header');
        act(() => { vi.advanceTimersByTime(3100); });
        expect(header).toHaveAttribute('inert');
        fireEvent.pointerMove(view(container), { pointerType: 'mouse', clientX: 300, clientY: 300 });
        expect(header).not.toHaveAttribute('inert');
        press('ArrowRight');
        expect(header).toHaveAttribute('inert');
        press('Tab');
        expect(header).not.toHaveAttribute('inert');
    });

    it('closes the options first and the comic second with Escape', () => {
        open();
        fireEvent.click(screen.getByRole('button', { name: 'View options' }));
        press('ArrowRight');
        expect(shown()).toEqual(['Page 1']);
        press('Escape');
        expect(screen.queryByRole('dialog')).toBeNull();
        expect(onClose).not.toHaveBeenCalled();
        press('Escape');
        expect(onClose).toHaveBeenCalledOnce();
    });

    it('shows the tips once on a device', async () => {
        localStorage.clear();
        const first = open();
        fireEvent.click(screen.getByRole('button', { name: 'Got it' }));
        first.unmount();
        open();
        await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull());
    });

    it('keeps its keys from the page behind it', () => {
        const behind = vi.fn();
        window.addEventListener('keydown', behind);
        open();
        press(' ');
        window.removeEventListener('keydown', behind);
        expect(behind).not.toHaveBeenCalled();
    });
});

it('says which page failed and tries it again', () => {
    open({ onPageFailed });
    fireEvent.error(screen.getByAltText('Page 1'));
    expect(onPageFailed).toHaveBeenCalledExactlyOnceWith(0);
    expect(screen.getByRole('alert')).toHaveTextContent("Couldn't load page 1.");
    fireEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(shown()).toEqual(['Page 1']);
});

it('can be closed when the comic has no pages', () => {
    open({ pages: [] });
    expect(screen.getByText('This comic has no pages.')).toBeInTheDocument();
    press('ArrowRight');
    press('End');
    press('Escape');
    expect(onClose).toHaveBeenCalledOnce();
});
