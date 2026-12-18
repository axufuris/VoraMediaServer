import { describe, expect, it } from 'vitest';
import type { SystemStats } from '../../../api/Streaming/streamingAdminService';
import { memoryDetail, memoryHealth, memorySummary } from './memoryHealth';

const GB = 1024 ** 3;
const MB = 1024 ** 2;

const stats = (overrides: Partial<SystemStats> = {}): SystemStats => ({
    cpuUsagePercentage: 1,
    ramUsageGb: 1.5,
    serverMemoryBytes: 1.5 * GB,
    serverMemorySource: 'Container',
    databaseMemoryBytes: 850 * MB,
    databaseMemorySource: 'Container',
    totalMemoryBytes: 32 * GB,
    diskTotalBytes: 0,
    diskFreeBytes: 0,
    ...overrides,
});

describe('memory health', () => {
    it('names the server, PostgreSQL and the total', () => {
        expect(memorySummary(stats())).toBe('Server 1.5 GB · PostgreSQL 850 MB · 32.0 GB total');
    });

    it('marks a PostgreSQL figure that is only its shared memory', () => {
        expect(memorySummary(stats({ databaseMemoryBytes: 128 * MB, databaseMemorySource: 'SharedMemory' }))).toBe('Server 1.5 GB · PostgreSQL 128 MB shared · 32.0 GB total');
        expect(memoryDetail(stats({ databaseMemorySource: 'SharedMemory' }))).toContain('shared memory only');
    });

    it('says when PostgreSQL could not be read', () => {
        expect(memorySummary(stats({ databaseMemoryBytes: null, databaseMemorySource: null }))).toBe('Server 1.5 GB · PostgreSQL unknown · 32.0 GB total');
        expect(memoryDetail(stats({ databaseMemoryBytes: null, databaseMemorySource: null }))).toContain("couldn't read");
    });

    it('shows only the server from a server too old to measure more', () => {
        const older: SystemStats = { cpuUsagePercentage: 1, ramUsageGb: 2, diskTotalBytes: 0, diskFreeBytes: 0 };

        expect(memorySummary(older)).toBe('Server 2.0 GB');
        expect(memoryDetail(older)).toBeUndefined();
        expect(memoryHealth(older)).toEqual({ tone: 'ok', badge: 'Healthy' });
    });

    it('is elevated from three quarters of the memory and high from nine tenths', () => {
        expect(memoryHealth(stats())).toEqual({ tone: 'ok', badge: 'Healthy' });
        expect(memoryHealth(stats({ serverMemoryBytes: 20 * GB, databaseMemoryBytes: 4.5 * GB })).badge).toBe('Elevated');
        expect(memoryHealth(stats({ serverMemoryBytes: 26 * GB, databaseMemoryBytes: 3 * GB }))).toEqual({ tone: 'error', badge: 'High' });
        expect(memoryHealth(null)).toEqual({ tone: 'neutral', badge: 'Loading' });
    });
});
