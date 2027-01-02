import { act, renderHook } from '@testing-library/react';
import type { ReactNode } from 'react';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { beforeEach, expect, it, vi } from 'vitest';
import { useAloudHint } from './useAloudHint';

const mocks = vi.hoisted(() => ({ claims: vi.fn(), dialog: { confirm: vi.fn() } }));
vi.mock('../../api/client', () => ({ tokenClaimsForServer: mocks.claims }));
vi.mock('../../dialogs', () => ({ useDialog: () => mocks.dialog }));

const wrapper = ({ children }: { children: ReactNode }) => <MemoryRouter>{children}</MemoryRouter>;
const show = (serverId?: string) => renderHook(() => ({ tell: useAloudHint(serverId), path: useLocation().pathname }), { wrapper });

beforeEach(() => vi.resetAllMocks());

it('is for admins only', () => {
    mocks.claims.mockReturnValue({ isAdmin: 'False' });
    expect(show().result.current.tell).toBeUndefined();
    mocks.claims.mockReturnValue(null);
    expect(show().result.current.tell).toBeUndefined();
});

it('names what is missing and opens the page of that server', async () => {
    mocks.claims.mockReturnValue({ isAdmin: 'True' });
    mocks.dialog.confirm.mockResolvedValue(true);
    const { result } = show('s2');
    await act(async () => result.current.tell?.({ text: true, voice: false }));
    expect(mocks.dialog.confirm.mock.calls[0][0].message).toBe('Download “Comics read aloud” on the Read-Along page in Admin.');
    expect(result.current.path).toBe('/admin/server/s2/read-along');
});

it('stays when asked to', async () => {
    mocks.claims.mockReturnValue({ isAdmin: true });
    mocks.dialog.confirm.mockResolvedValue(false);
    const { result } = show();
    await act(async () => result.current.tell?.({ text: true, voice: true }));
    expect(mocks.dialog.confirm.mock.calls[0][0].message).toContain("“Comics read aloud” and “Vora's voices”");
    expect(result.current.path).toBe('/');
});
