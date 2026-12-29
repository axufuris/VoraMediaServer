import { streamingService } from './streamingService';

export async function finishStreamSession(sessionId: string, position: number, duration: number, paused: boolean, serverId?: string): Promise<void> {
    try {
        await streamingService.pingSession(sessionId, position, duration, paused, serverId);
    } finally {
        await streamingService.stopSession(sessionId, serverId);
    }
}
