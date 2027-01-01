import { fireEvent, render, screen } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import ComicReader from './ComicReader';
import { SETTINGS_KEY } from './comicReaderSettings';
import { madeUpPages } from './madeUpPages';

const onProgress = vi.fn();
const onGuidedChange = vi.fn();
const onPageFailed = vi.fn();
const panels = [{ left: 0, top: 0, width: 0.5, height: 1 }, { left: 0.5, top: 0, width: 0.5, height: 1 }];
const findPanels = vi.fn();

const press = (key: string) => fireEvent.keyDown(document.activeElement ?? document.body, { key });
const where = () => screen.getByRole('status').textContent;
const pages = (count: number, creditsLast = false) => madeUpPages(count).map(page => creditsLast && page.index === count - 1
    ? { ...page, isCredits: true }
    : { ...page, panelsAddress: `/made-up/${page.index}/panels` });

function open(props: Partial<Parameters<typeof ComicReader>[0]> = {}) {
    return render(
        <ComicReader title="Harbor Lights 1" pages={pages(3)} onProgress={onProgress} onClose={vi.fn()} onPageFailed={onPageFailed} findPanels={findPanels} startsGuided onGuidedChange={onGuidedChange} {...props} />,
    );
}

beforeEach(() => {
    localStorage.clear();
    localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true }));
    vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(1440);
    vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(900);
    findPanels.mockResolvedValue(panels);
});

afterEach(() => {
    vi.restoreAllMocks();
    vi.clearAllMocks();
});

it('shows the page, then each panel, then the next page', async () => {
    open();
    press('ArrowRight');
    await screen.findByText('Page 1 of 3 · Panel 1 of 2', { selector: '[role=status]' });
    press('ArrowRight');
    expect(where()).toBe('Page 1 of 3 · Panel 2 of 2');
    press(' ');
    expect(where()).toBe('Page 2 of 3');
    press('ArrowLeft');
    expect(where()).toBe('Page 1 of 3 · Panel 2 of 2');
});

it('starts at the first panel when the whole page is not wanted first', async () => {
    localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true, wholePageFirst: false }));
    open();
    await screen.findByText('Page 1 of 3 · Panel 1 of 2', { selector: '[role=status]' });
});

it('asks again in the other order and steps the other way for right to left', async () => {
    open({ rightToLeft: true });
    press('ArrowLeft');
    await screen.findByText('Page 1 of 3 · Panel 1 of 2', { selector: '[role=status]' });
    expect(findPanels).toHaveBeenCalledWith('/made-up/0/panels', true);
});

it('shows a page whole when its panels cannot be found', async () => {
    vi.spyOn(console, 'warn').mockImplementation(() => undefined);
    findPanels.mockRejectedValue(new Error('gone'));
    open();
    await vi.waitFor(() => expect(onPageFailed).toHaveBeenCalledWith(0));
    press('ArrowRight');
    expect(where()).toBe('Page 2 of 3');
});

it('skips the credits page and still finishes the comic', () => {
    findPanels.mockResolvedValue([]);
    open({ pages: pages(3, true).map(page => ({ ...page, panelsAddress: undefined })), startPage: 1 });
    expect(onProgress).toHaveBeenLastCalledWith(1, 2 / 3);
    press('ArrowRight');
    expect(where()).toBe('The end');
    expect(onProgress).toHaveBeenLastCalledWith(2, 1);
});

it('goes on and off with G and says so', () => {
    open({ startsGuided: false });
    expect(findPanels).not.toHaveBeenCalled();
    press('g');
    expect(onGuidedChange).toHaveBeenLastCalledWith(true);
    expect(findPanels).toHaveBeenCalled();
    press('g');
    expect(onGuidedChange).toHaveBeenLastCalledWith(false);
});

it('is not offered for a webtoon', () => {
    localStorage.setItem(SETTINGS_KEY, JSON.stringify({ tipsSeen: true, view: 'webtoon' }));
    open();
    expect(screen.queryByRole('button', { name: 'Guided View' })).toBeNull();
    press('g');
    expect(onGuidedChange).not.toHaveBeenCalled();
});
