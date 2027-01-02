import { afterEach, beforeEach, expect, it, vi } from 'vitest';
import { timeshiftService } from './timeshiftService';
import { serverVault } from '../../utils/serverVault';

const fetched = vi.fn();

beforeEach(() => {
    localStorage.clear();
    fetched.mockReset().mockResolvedValue(new Response());
    vi.stubGlobal('fetch', fetched);
});

afterEach(() => vi.unstubAllGlobals());

it('stops at the address the page was opened at when no server is saved', () => {
    timeshiftService.stopTimeshiftBeacon();

    expect(fetched).toHaveBeenCalledWith(`${window.location.origin}/api/iptv/timeshift/stop`, expect.objectContaining({ method: 'POST', keepalive: true }));
});

it('stops on the server that plays', () => {
    serverVault.addOrUpdateServer({ id: 'home', name: 'Home', url: 'https://home.example.com', token: 'profile', profileId: 'p', isAdmin: false });

    timeshiftService.stopTimeshiftBeacon('home');

    expect(fetched).toHaveBeenCalledWith('https://home.example.com/api/iptv/timeshift/stop', expect.objectContaining({ headers: expect.objectContaining({ Authorization: 'Bearer profile' }) }));
});
