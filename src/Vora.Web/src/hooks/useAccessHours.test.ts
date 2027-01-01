import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderHook, waitFor } from '@testing-library/react';
import type { OpenTime } from '../api/Downloads/downloadService';
import { fakeDownloads, PROFILE } from '../test/fakeDownloads';
import { useAccessHours } from './useAccessHours';

const mocks = vi.hoisted(() => ({ getMyAccessHours: vi.fn() }));
vi.mock('../api/client', () => ({ profileIdForServer: () => '11111111-1111-4111-8111-111111111111', userIdForServer: () => null, tokenClaimsForServer: () => null }));
vi.mock('../api/Users/userService', () => ({ userService: {} }));
vi.mock('../api/Users/profileService', () => ({ profileService: { getMyAccessHours: mocks.getMyAccessHours } }));

const offlineWith = (openTimes: OpenTime[] | null) => {
    const fake = fakeDownloads(true);
    fake.texts.set(`${PROFILE}//profile.json`, JSON.stringify({ id: PROFILE, accountId: 'one', name: 'Robin', imageUrl: null, hasPin: false }));
    fake.texts.set(`${PROFILE}//check.json`, JSON.stringify({ checkedAt: Date.now(), validForSeconds: null, allowed: true, blocked: false, openTimes }));
};

describe('useAccessHours without the server', () => {
    afterEach(() => { delete window.voraDesktop; });

    it('goes by the hours kept with the downloads', async () => {
        const from = new Date(Date.now() + 2 * 24 * 60 * 60_000).toISOString();
        offlineWith([{ from, until: new Date(Date.now() + 3 * 24 * 60 * 60_000).toISOString() }]);

        const { result } = renderHook(() => useAccessHours());

        expect(result.current).toBe('asking');
        await waitFor(() => expect(result.current).toMatchObject({ isOpen: false, message: expect.stringMatching(/^Robin can use Vora again on \w+ at /) as string }));
        expect(mocks.getMyAccessHours).not.toHaveBeenCalled();
    });

    it('is open for a profile without hours', async () => {
        offlineWith(null);

        const { result } = renderHook(() => useAccessHours());

        await waitFor(() => expect(result.current).toBe('open'));
    });
});
