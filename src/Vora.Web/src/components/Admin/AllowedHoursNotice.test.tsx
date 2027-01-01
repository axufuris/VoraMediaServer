import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import AllowedHoursNotice from './AllowedHoursNotice';

const mocks = vi.hoisted(() => ({ get: vi.fn(), dismiss: vi.fn() }));
vi.mock('../../api/System/allowedHoursNoticeService', () => ({ allowedHoursNoticeService: mocks }));
vi.mock('../../api/client', () => ({ userIdForServer: () => 'mine' }));

const TITLE = 'Allowed hours now count';
const show = () => render(<MemoryRouter><AllowedHoursNotice /></MemoryRouter>);

beforeEach(() => {
    sessionStorage.clear();
    mocks.dismiss.mockResolvedValue(undefined);
    mocks.get.mockResolvedValue({
        timeZone: 'America/Chicago',
        profiles: [
            { profileId: 'kid', profileName: 'Kid', accountId: 'MINE', accountName: 'Me' },
            { profileId: 'teen', profileName: 'Teen', accountId: 'theirs', accountName: 'Sam' },
        ],
    });
});

afterEach(() => {
    cleanup();
    vi.clearAllMocks();
});

describe('AllowedHoursNotice', () => {
    it('names the profiles and the time zone, and links to what can be changed', async () => {
        show();

        expect(await screen.findByRole('heading', { name: TITLE })).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Kid' })).toHaveAttribute('href', '/account?schedule=kid');
        expect(screen.getByText(/on Sam's account/)).toBeInTheDocument();
        expect(screen.getByText('America/Chicago')).toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Change the server time zone' })).toHaveAttribute('href', '/admin/settings');
    });

    it('is ended for good by Got it, and only put off by Remind me later', async () => {
        const first = show();
        fireEvent.click(await screen.findByRole('button', { name: 'Remind me later' }));
        await waitFor(() => expect(screen.queryByRole('heading', { name: TITLE })).toBeNull());
        expect(mocks.dismiss).not.toHaveBeenCalled();
        first.unmount();

        sessionStorage.clear();
        show();
        fireEvent.click(await screen.findByRole('button', { name: 'Got it' }));
        await waitFor(() => expect(screen.queryByRole('heading', { name: TITLE })).toBeNull());
        expect(mocks.dismiss).toHaveBeenCalledTimes(1);
    });

    it('stays and says so when the answer could not be saved', async () => {
        mocks.dismiss.mockRejectedValue(new Error('offline'));
        show();

        fireEvent.click(await screen.findByRole('button', { name: 'Got it' }));

        expect(await screen.findByRole('alert')).toHaveTextContent('could not be saved');
    });

    it('shows nothing when there is nothing to tell', async () => {
        mocks.get.mockResolvedValue({ timeZone: '', profiles: [] });
        show();

        await waitFor(() => expect(mocks.get).toHaveBeenCalled());
        expect(screen.queryByRole('heading', { name: TITLE })).toBeNull();
    });
});
