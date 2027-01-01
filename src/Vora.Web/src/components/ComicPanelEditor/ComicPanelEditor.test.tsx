import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { DialogProvider } from '../../dialogs';
import { madeUpPages } from '../ComicReader/madeUpPages';
import ComicPanelEditor from './ComicPanelEditor';

const two = [{ left: 0, top: 0, width: 1, height: 0.5 }, { left: 0, top: 0.5, width: 1, height: 0.5 }];
const calls = { loadPanels: vi.fn(), savePanels: vi.fn(), resetPanels: vi.fn(), saveCredits: vi.fn(), onClose: vi.fn() };

const press = (key: string, more = {}) => fireEvent.keyDown(document.activeElement ?? document.body, { key, ...more });
const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }));
const open = async () => {
    render(<DialogProvider><ComicPanelEditor title="Harbor Lights 1" pages={madeUpPages(3)} rightToLeft={false} {...calls} /></DialogProvider>);
    await screen.findByText('Page 1 of 3 · 2 panels');
};
const drag = (from: [number, number], to: [number, number], target: Element, more = {}) => {
    fireEvent.pointerDown(target, { pointerId: 1, button: 0, clientX: from[0], clientY: from[1], ...more });
    fireEvent.pointerMove(target, { pointerId: 1, clientX: to[0], clientY: to[1] });
    fireEvent.pointerUp(target, { pointerId: 1, clientX: to[0], clientY: to[1] });
};
const box = (at: number) => {
    const found = document.querySelector(`[data-panel="${at}"]`);
    if (!found) throw new Error(`No panel ${at}`);
    return found;
};

beforeEach(() => {
    vi.spyOn(HTMLElement.prototype, 'clientWidth', 'get').mockReturnValue(1048);
    vi.spyOn(HTMLElement.prototype, 'clientHeight', 'get').mockReturnValue(1048);
    vi.spyOn(HTMLElement.prototype, 'getBoundingClientRect').mockReturnValue(new DOMRect(0, 0, 1000, 1000));
    vi.spyOn(console, 'error').mockImplementation(() => undefined);
    calls.loadPanels.mockResolvedValue(two);
    calls.savePanels.mockResolvedValue(undefined);
    calls.resetPanels.mockResolvedValue([two[0]]);
    calls.saveCredits.mockResolvedValue(undefined);
});

afterEach(() => {
    vi.restoreAllMocks();
    vi.clearAllMocks();
});

it('moves a panel by dragging it, saves it and undoes it', async () => {
    await open();
    drag([500, 250], [500, 350], box(0));
    await waitFor(() => expect(calls.savePanels).toHaveBeenLastCalledWith(0, [{ ...two[0], top: 0.1 }, two[1]]));
    expect(await screen.findByText('Saved')).toBeInTheDocument();

    press('z', { ctrlKey: true });
    await waitFor(() => expect(calls.savePanels).toHaveBeenLastCalledWith(0, two));
    expect(screen.getByRole('button', { name: 'Undo' })).toBeDisabled();
});

it('draws on top of a panel with Shift, and a click changes nothing', async () => {
    await open();
    drag([500, 250], [501, 250], box(0));
    expect(calls.savePanels).not.toHaveBeenCalled();
    expect(screen.getByRole('button', { name: 'Panel 1' })).toHaveAttribute('aria-pressed', 'true');

    drag([100, 100], [300, 400], box(0), { shiftKey: true });
    await waitFor(() => expect(calls.savePanels).toHaveBeenLastCalledWith(0, [...two, { left: 0.1, top: 0.1, width: 0.2, height: 0.3 }]));
});

it('changes the order, splits, deletes and nudges from the list and the keyboard', async () => {
    await open();
    click('Move panel 2 earlier');
    await waitFor(() => expect(calls.savePanels).toHaveBeenLastCalledWith(0, [two[1], two[0]]));
    click('Split side by side');
    expect(screen.getByText('Page 1 of 3 · 3 panels')).toBeInTheDocument();
    press('Delete');
    expect(screen.getByText('Page 1 of 3 · 2 panels')).toBeInTheDocument();
    click('Panel 2');
    press('ArrowUp', { shiftKey: true });
    await waitFor(() => expect(calls.savePanels.mock.lastCall?.[1][1]).toEqual({ ...two[0], height: 0.495 }));
});

it('goes back to what Vora finds and marks a credits page', async () => {
    await open();
    click('Show the page whole');
    await waitFor(() => expect(calls.savePanels).toHaveBeenLastCalledWith(0, []));
    click('Use the panels Vora finds');
    expect(await screen.findByText('Page 1 of 3 · 1 panel')).toBeInTheDocument();
    fireEvent.click(screen.getByRole('switch', { name: 'Credits page' }));
    await waitFor(() => expect(calls.saveCredits).toHaveBeenCalledWith(0, true));
    expect(screen.getByRole('switch', { name: 'Credits page' })).toBeChecked();
});

it('keeps each page apart', async () => {
    await open();
    click('Show the page whole');
    press('ArrowRight');
    expect(await screen.findByText('Page 2 of 3 · 2 panels')).toBeInTheDocument();
    press('ArrowLeft');
    expect(screen.getByText('Page 1 of 3 · 0 panels')).toBeInTheDocument();
    expect(calls.loadPanels).toHaveBeenCalledTimes(2);
});

it('says when a change was not saved, and asks before leaving', async () => {
    await open();
    calls.savePanels.mockRejectedValueOnce(new Error('offline')).mockRejectedValueOnce(new Error('offline'));
    click('Delete panel 1');
    expect(await screen.findByText("Couldn't save")).toBeInTheDocument();
    click('Done');
    fireEvent.click(await screen.findByRole('button', { name: 'Stay' }));
    await act(async () => undefined);
    expect(calls.onClose).not.toHaveBeenCalled();

    click('Try again');
    await waitFor(() => expect(calls.savePanels).toHaveBeenCalledTimes(2));
    await screen.findByText("Couldn't save");
    click('Try again');
    expect(await screen.findByText('Saved')).toBeInTheDocument();
    click('Done');
    await waitFor(() => expect(calls.onClose).toHaveBeenCalled());
});
