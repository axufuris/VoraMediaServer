import { describe, it, expect, vi, beforeEach } from 'vitest';
import { act, renderHook, waitFor } from '@testing-library/react';
import type { SmartListEntry } from '../../../../api/Collections/smartListService';

const handlers = new Map<string, (payload: unknown) => void>();
vi.mock('../../../../hooks/useSignalREvent', () => ({
    useSignalREvent: (event: string, callback: (payload: unknown) => void) => { handlers.set(event, callback); },
}));

const getContinueListening = vi.fn();
vi.mock('../../../../api/Music/musicService', () => ({
    musicService: { getContinueListening: (...args: unknown[]) => getContinueListening(...args) },
}));

import { useMusicResume, MUSIC_RESUME_LIMIT } from './useMusicResume';

const playlist: SmartListEntry = {
    kind: 'MusicResume', id: 'p1', title: 'Road trip',
    musicResume: { kind: 'Playlist', id: 'p1', title: 'Road trip', artworkUrls: [], trackCount: 3, playedAt: '2026-11-19T20:00:00Z', source: 'Playlist', sourceId: 'p1', trackIndex: 1 },
};

describe('useMusicResume', () => {
    beforeEach(() => {
        handlers.clear();
        getContinueListening.mockReset();
    });

    it('loads the row when the page opens', async () => {
        getContinueListening.mockResolvedValue([playlist]);

        const { result } = renderHook(() => useMusicResume('s1'));

        await waitFor(() => expect(result.current.items).toEqual([playlist]));
        expect(getContinueListening).toHaveBeenCalledWith(MUSIC_RESUME_LIMIT, 's1', { podcasts: false });
    });

    it('reloads when the server says the row changed for the profile', async () => {
        getContinueListening.mockResolvedValueOnce([]).mockResolvedValueOnce([playlist]);
        const { result } = renderHook(() => useMusicResume('s1'));
        await waitFor(() => expect(getContinueListening).toHaveBeenCalledTimes(1));

        act(() => handlers.get('MusicResumeUpdated')?.('profile-1'));

        await waitFor(() => expect(result.current.items).toEqual([playlist]));
    });

    it('keeps the row it has when a reload fails', async () => {
        const error = vi.spyOn(console, 'error').mockImplementation(() => { });
        getContinueListening.mockResolvedValueOnce([playlist]).mockRejectedValueOnce(new Error('offline'));
        const { result } = renderHook(() => useMusicResume('s1'));
        await waitFor(() => expect(result.current.items).toEqual([playlist]));

        act(() => result.current.reload());

        await waitFor(() => expect(error).toHaveBeenCalled());
        expect(result.current.items).toEqual([playlist]);
        error.mockRestore();
    });
});
