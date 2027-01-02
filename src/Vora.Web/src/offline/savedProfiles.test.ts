import { afterEach, describe, expect, it, vi } from 'vitest';
import { bookInfo, fakeDownloads, PROFILE, savedDownload } from '../test/fakeDownloads';
import { removeOtherAccounts } from './savedProfiles';

const mocks = vi.hoisted(() => ({ accountId: 'first' }));
vi.mock('../api/client', () => ({ userIdForServer: () => mocks.accountId, tokenClaimsForServer: () => null }));
vi.mock('../api/Users/userService', () => ({ userService: {} }));

describe('downloads of another account', () => {
    afterEach(() => { delete window.voraDesktop; });

    it('are removed once somebody else signs in, and kept for the same account', async () => {
        const fake = fakeDownloads();
        fake.put(savedDownload(bookInfo()));
        fake.texts.set(`${PROFILE}//profile.json`, JSON.stringify({ id: PROFILE, accountId: 'FIRST', name: 'Robin' }));

        await removeOtherAccounts();
        expect(fake.bridge.removeProfile).not.toHaveBeenCalled();

        mocks.accountId = 'second';
        await removeOtherAccounts();
        expect(fake.bridge.removeProfile).toHaveBeenCalledWith(PROFILE);
    });
});
