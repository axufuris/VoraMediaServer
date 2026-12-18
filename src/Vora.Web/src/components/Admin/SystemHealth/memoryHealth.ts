import type { MemorySource, SystemStats } from '../../../api/Streaming/streamingAdminService';
import type { HealthTone } from '../Storage/storageKinds';
import { formatBytes } from '../../../utils/formatBytes';

const GB = 1024 ** 3;

function serverBytes(stats: SystemStats): number {
    return stats.serverMemoryBytes ?? stats.ramUsageGb * GB;
}

function databasePart(stats: SystemStats): string {
    if (stats.databaseMemoryBytes == null) return 'PostgreSQL unknown';
    const shared = stats.databaseMemorySource === 'SharedMemory' ? ' shared' : '';
    return `PostgreSQL ${formatBytes(stats.databaseMemoryBytes)}${shared}`;
}

// One line for the System Health row: the server, PostgreSQL and what the server can use.
export function memorySummary(stats: SystemStats | null): string {
    if (!stats) return '—';
    const parts = [`Server ${formatBytes(serverBytes(stats))}`];
    if (stats.serverMemoryBytes !== undefined) parts.push(databasePart(stats));
    if (stats.totalMemoryBytes) parts.push(`${formatBytes(stats.totalMemoryBytes)} total`);
    return parts.join(' · ');
}

const SERVER_SOURCE: Record<MemorySource, string> = {
    Container: "Server: Vora's container, transcodes included, as docker stats shows it.",
    Process: 'Server: the Vora server process.',
    Processes: 'Server: the Vora server processes.',
    SharedMemory: 'Server: shared memory only.',
};

const DATABASE_SOURCE: Record<MemorySource, string> = {
    Container: "PostgreSQL: its container, as docker stats shows it.",
    Process: 'PostgreSQL: its server process.',
    Processes: 'PostgreSQL: its processes on this computer.',
    SharedMemory: "PostgreSQL: its shared memory only. Vora's database user may not read the database server's memory figures, so the rest isn't counted.",
};

export function memoryDetail(stats: SystemStats | null): string | undefined {
    if (!stats?.serverMemorySource) return undefined;
    const database = stats.databaseMemorySource ? DATABASE_SOURCE[stats.databaseMemorySource] : "PostgreSQL: Vora couldn't read its memory.";
    const total = stats.totalMemoryBytes ? ` Total: the memory the server can use (its container's limit, or the computer's memory).` : '';
    return `${SERVER_SOURCE[stats.serverMemorySource]} ${database}${total}`;
}

// Toned by how much of the server's memory Vora and PostgreSQL hold together.
export function memoryHealth(stats: SystemStats | null): { tone: HealthTone; badge: string } {
    if (!stats) return { tone: 'neutral', badge: 'Loading' };
    if (!stats.totalMemoryBytes) return { tone: 'ok', badge: 'Healthy' };
    const share = (serverBytes(stats) + (stats.databaseMemoryBytes ?? 0)) / stats.totalMemoryBytes;
    if (share >= 0.9) return { tone: 'error', badge: 'High' };
    if (share >= 0.75) return { tone: 'warn', badge: 'Elevated' };
    return { tone: 'ok', badge: 'Healthy' };
}
