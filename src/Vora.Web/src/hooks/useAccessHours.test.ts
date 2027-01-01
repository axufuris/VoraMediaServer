import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderHook, waitFor } from '@testing-library/react';
import { fakeDownloads, PROFILE } from '../test/fakeDownloads';
import { useAccessHours } from './useAccessHours';

const mocks = vi.hoisted(() => ({ getMyAccessHours: vi.fn() }));
vi.mock('../api/client', () => ({ profileIdForServer: () => '11111111-1111-1111-1111-111111111111', userIdForServer: () => null, tokenClaimsForServer: () => null }));
vi.mock('../api/Users/userService', () => ({ userService: {} }));
vi.mock('../api/Users/profileService', () => ({ profileService: { getMyAccessHours: mocks.getMyAccessHours } }));

const offlineWith = (blocks: { dayOfWeek: number; startTime: string; endTime: string }[]) => {
    const fake = fakeDownloads(true);
    for (const id of [PROFILE, '11111111-1111-1111-1111-111111111111']) {
        fake.texts.set(`${id}//profile.json`, JSON.stringify({ id, accountId: 'a', name: 'Robin', hours: { timeZone: 'UTC', blocks } }));
    }
};

describe('useAccessHours without the server', () => {
    afterEach(() => { delete window.voraDesktop; });

    it('goes by the hours kept with the downloads', async () => {
        offlineWith([{ dayOfWeek: (new Date().getUTCDay() + 3) % 7, startTime: '08:00', endTime: '20:00' }]);

        const { result } = renderHook(() => useAccessHours());

        expect(result.current).toBe('asking');
        await waitFor(() => expect(result.current).toMatchObject({ isOpen: false, message: expect.stringMatching(/^Robin can use Vora again on \w+ at 8:00 AM\.$/) as string }));
        expect(mocks.getMyAccessHours).not.toHaveBeenCalled();
    });

    it('is open for a profile without hours', async () => {
        offlineWith([]);

        const { result } = renderHook(() => useAccessHours());

        await waitFor(() => expect(result.current).toBe('open'));
    });
});
