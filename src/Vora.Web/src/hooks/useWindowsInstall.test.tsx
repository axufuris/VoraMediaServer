import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderHook, waitFor } from '@testing-library/react';

const mocks = vi.hoisted(() => ({ getVersion: vi.fn() }));
vi.mock('../api/System/versionService', () => ({ versionService: { getVersion: mocks.getVersion } }));

import { useWindowsInstall } from './useWindowsInstall';

describe('knowing the server was installed on Windows', () => {
    beforeEach(() => { mocks.getVersion.mockReset(); });

    it('is true when the server says so, asking that server', async () => {
        mocks.getVersion.mockResolvedValue({ version: '1.5.0', isPrerelease: false, windowsInstall: true });

        const { result } = renderHook(() => useWindowsInstall('s1'));

        await waitFor(() => expect(result.current).toBe(true));
        expect(mocks.getVersion).toHaveBeenCalledWith('s1');
    });

    it('is false for a container, and for an older server that does not say', async () => {
        mocks.getVersion.mockResolvedValue({ version: '1.4.0', isPrerelease: false });

        const { result } = renderHook(() => useWindowsInstall());

        await waitFor(() => expect(mocks.getVersion).toHaveBeenCalled());
        expect(result.current).toBe(false);
    });

    it('is false when the version cannot be read', async () => {
        mocks.getVersion.mockRejectedValue(new Error('offline'));

        const { result } = renderHook(() => useWindowsInstall());

        await waitFor(() => expect(mocks.getVersion).toHaveBeenCalled());
        expect(result.current).toBe(false);
    });
});
