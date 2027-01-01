import { beforeEach, describe, expect, it, vi } from 'vitest';
import { downloadService } from './downloadService';

const mocks = vi.hoisted(() => ({ post: vi.fn(), signedInAs: null as string | null }));
vi.mock('../client', () => ({
    apiClient: { post: mocks.post },
    tokenClaimsForServer: () => (mocks.signedInAs ? { sub: mocks.signedInAs } : null),
}));

describe('downloadService', () => {
    beforeEach(() => {
        mocks.post.mockReset().mockResolvedValue({ data: { items: [], results: [] } });
        mocks.signedInAs = 'ROBIN';
    });

    const calls = () => [downloadService.check('robin', null, []), downloadService.prepare('robin', []), downloadService.sendProgress('robin', [])];

    it('asks while the profile is the one signed in', async () => {
        await Promise.all(calls());
        expect(mocks.post).toHaveBeenCalledTimes(3);
    });

    it.each(['account', 'kit', null])('sends nothing for the profile with the sign-in of %s', async signedInAs => {
        mocks.signedInAs = signedInAs;
        const results = await Promise.allSettled(calls());
        expect(results.every(({ status }) => status === 'rejected')).toBe(true);
        expect(mocks.post).not.toHaveBeenCalled();
    });
});
