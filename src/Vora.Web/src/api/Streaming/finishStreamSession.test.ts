import { describe, it, expect, vi, beforeEach } from 'vitest';
import { streamingService } from './streamingService';
import { finishStreamSession } from './finishStreamSession';

vi.mock('./streamingService', () => ({
    streamingService: {
        pingSession: vi.fn(() => Promise.resolve()),
        stopSession: vi.fn(() => Promise.resolve()),
    },
}));

describe('finishStreamSession', () => {
    beforeEach(() => vi.clearAllMocks());

    it('saves the last position, then stops the session', async () => {
        await finishStreamSession('session-1', 42, 1200, true, 'server-1');

        expect(streamingService.pingSession).toHaveBeenCalledWith('session-1', 42, 1200, true, 'server-1');
        expect(streamingService.stopSession).toHaveBeenCalledWith('session-1', 'server-1');
    });

    it('still stops the session when the last ping fails', async () => {
        vi.mocked(streamingService.pingSession).mockRejectedValueOnce(new Error('offline'));

        await expect(finishStreamSession('session-1', 42, 1200, false)).rejects.toThrow('offline');

        expect(streamingService.stopSession).toHaveBeenCalledWith('session-1', undefined);
    });
});
