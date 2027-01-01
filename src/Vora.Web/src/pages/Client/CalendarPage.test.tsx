import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { DialogProvider } from '../../dialogs';
import CalendarPage from './CalendarPage';

const mocks = vi.hoisted(() => ({ getEvents: vi.fn(), toggle: vi.fn(), getFavorites: vi.fn(), addFavorite: vi.fn(), removeFavorite: vi.fn() }));

vi.mock('../../api/Discovery/calendarService', () => ({
    calendarService: { getEvents: mocks.getEvents },
}));

vi.mock('../../api/Watchlist/watchlistService', () => ({ watchlistService: { toggle: mocks.toggle } }));

vi.mock('../../api/Favorites/favoriteService', () => ({ favoriteService: mocks }));
vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: () => undefined }));

const renderPage = () => render(<MemoryRouter><DialogProvider><CalendarPage /></DialogProvider></MemoryRouter>);

const activeView = () => screen.getAllByRole('button').find(b => b.getAttribute('aria-pressed') === 'true')?.textContent;

const middayToday = () => {
    const noon = new Date();
    noon.setHours(12, 0, 0, 0);
    return noon;
};

const episodeOn = (day: Date) => ({
    id: 'ev-1',
    title: 'Severance',
    subTitle: 'S3 · E1',
    mediaType: 'Episode',
    releaseDate: day.toISOString(),
    releaseType: 'Digital',
    contentRating: 'TV-MA',
    isInLibrary: true,
    isWatchlisted: false,
});

const longDay = (day: Date) => day.toLocaleDateString(undefined, { weekday: 'long', month: 'long', day: 'numeric' });

beforeEach(() => {
    localStorage.clear();
    mocks.getEvents.mockResolvedValue([]);
    mocks.getFavorites.mockResolvedValue({ titles: [], series: [], people: [] });
    mocks.addFavorite.mockReset().mockResolvedValue(undefined);
});

describe('books on the calendar', () => {
    it('keeps a book on the day it names, whatever the time zone', async () => {
        const today = new Date();
        const day = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
        mocks.getEvents.mockResolvedValue([{ ...episodeOn(today), releaseDate: `${day}T00:00:00Z`, title: 'Salt and Clockwork', mediaType: 'EBook', releaseType: 'EBook' }]);
        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Day' }));

        expect((await screen.findAllByText('Salt and Clockwork')).length).toBeGreaterThan(0);
    });

    it('names the format and explains the colour only when there are books', async () => {
        mocks.getEvents.mockResolvedValue([{ ...episodeOn(middayToday()), title: 'The Paper Lighthouse', subTitle: 'Ada Example', mediaType: 'Audiobook', releaseType: 'Audiobook' }]);
        renderPage();

        expect((await screen.findAllByText('The Paper Lighthouse')).length).toBeGreaterThan(0);
        expect(screen.getAllByText('Audiobook').length).toBeGreaterThan(0);
        expect(screen.getByText('Books and comics')).toBeInTheDocument();
    });
});

describe('the calendar filter', () => {
    const show = (day: Date) => [
        { ...episodeOn(day), isFollowed: true },
        { ...episodeOn(day), id: 'ev-2', title: 'The Paper Lighthouse', subTitle: 'Ada Example', mediaType: 'EBook', isInLibrary: false, externalId: 'hc:77', externalProviderId: 'chaptarr_requester' },
    ];
    const openDay = async () => {
        mocks.getEvents.mockResolvedValue(show(middayToday()));
        const page = renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Day' }));
        await screen.findByText('Severance');
        return page;
    };

    it('narrows to the kinds picked and keeps them across a reload', async () => {
        const { unmount } = await openDay();
        fireEvent.click(screen.getByRole('button', { name: 'Books' }));
        expect(screen.queryByText('Severance')).not.toBeInTheDocument();
        expect(screen.getByText('The Paper Lighthouse')).toBeInTheDocument();
        unmount();

        renderPage();
        expect(screen.getByRole('button', { name: 'Books' })).toHaveAttribute('aria-pressed', 'true');
        fireEvent.click(screen.getByRole('button', { name: 'All' }));
        expect((await screen.findAllByText('Severance')).length).toBeGreaterThan(0);
    });

    it('shows only what the profile follows', async () => {
        await openDay();
        fireEvent.click(screen.getByRole('button', { name: 'Only what I follow' }));

        expect(screen.getByText('Severance')).toBeInTheDocument();
        expect(screen.queryByText('The Paper Lighthouse')).not.toBeInTheDocument();
    });

    it('offers only the kinds the server has', async () => {
        renderPage();

        expect(await screen.findByRole('button', { name: 'TV Shows' })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: 'Comics' })).not.toBeInTheDocument();
    });

    it('puts a coming book on Want to Read from its entry', async () => {
        mocks.toggle.mockResolvedValue(true);
        await openDay();
        fireEvent.click(screen.getByText('The Paper Lighthouse'));
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Add to Want to Read' }));

        await waitFor(() => expect(mocks.toggle).toHaveBeenCalledWith(
            { externalId: 'hc:77', providerId: 'chaptarr_requester' },
            expect.objectContaining({ type: 'EBook', title: 'The Paper Lighthouse', author: 'Ada Example' }), undefined));
        await waitFor(() => expect(mocks.getEvents.mock.calls.length).toBeGreaterThan(2));
    });
});

describe('favorites on the calendar', () => {
    const openMenu = async (ev: object) => {
        mocks.getEvents.mockResolvedValue([{ ...episodeOn(middayToday()), externalId: 'x', externalProviderId: 'p', ...ev }]);
        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Day' }));
        fireEvent.contextMenu(await screen.findByText('Harbour Tales'));
    };

    it.each([
        [{ title: 'Harbour Tales', mediaType: 'EBook', bookSeriesId: 'series-1' }, 'series', 'series-1'],
        [{ title: 'Harbour Tales', mediaType: 'Comic', libraryItemId: 'comic-1' }, 'titles', 'comic-1'],
    ])('adds the series of %o', async (ev, kind, id) => {
        await openMenu(ev);
        const asked = mocks.getEvents.mock.calls.length;
        fireEvent.click(await screen.findByRole('menuitem', { name: 'Add series to favorites' }));

        await waitFor(() => expect(mocks.addFavorite).toHaveBeenCalledWith(kind, id, undefined));
        await waitFor(() => expect(mocks.getEvents.mock.calls.length).toBeGreaterThan(asked));
    });

    it('offers nothing for a series the library does not have', async () => {
        await openMenu({ title: 'Harbour Tales', mediaType: 'EBook' });

        expect(await screen.findByRole('menuitem', { name: 'Add to Want to Read' })).toBeInTheDocument();
        expect(screen.queryByRole('menuitem', { name: /favorites/ })).not.toBeInTheDocument();
    });
});

describe('CalendarPage view mode', () => {

    it('opens on Week when nothing is saved', async () => {
        renderPage();

        expect(await screen.findByRole('button', { name: 'Week' })).toHaveAttribute('aria-pressed', 'true');
    });

    it('keeps a chosen view across a reload', async () => {
        const { unmount } = renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Month' }));
        unmount();

        renderPage();

        expect(await screen.findByRole('button', { name: 'Month' })).toHaveAttribute('aria-pressed', 'true');
    });

    // The key was renamed with the default, so a Month saved under the old
    // default doesn't keep an existing browser on Month.
    it('ignores a view saved under the old key', async () => {
        localStorage.setItem('calendar_view_mode', 'month');

        renderPage();

        await screen.findByRole('button', { name: 'Week' });
        expect(activeView()).toBe('Week');
    });
});

describe('CalendarPage day list for phones', () => {
    it('lists every day of the week with what releases on it', async () => {
        const today = middayToday();
        mocks.getEvents.mockResolvedValue([episodeOn(today)]);

        renderPage();

        const todaySection = await screen.findByRole('region', { name: longDay(today) });
        expect(await within(todaySection).findByText('Severance')).toBeInTheDocument();
        expect(screen.getAllByRole('region')).toHaveLength(7);
    });

    it('lists only the days with releases in the month view', async () => {
        const today = middayToday();
        mocks.getEvents.mockResolvedValue([episodeOn(today)]);

        renderPage();
        fireEvent.click(await screen.findByRole('button', { name: 'Month' }));

        const todaySection = await screen.findByRole('region', { name: longDay(today) });
        expect(within(todaySection).getByText('Severance')).toBeInTheDocument();
        expect(screen.getAllByRole('region')).toHaveLength(1);
    });
});
