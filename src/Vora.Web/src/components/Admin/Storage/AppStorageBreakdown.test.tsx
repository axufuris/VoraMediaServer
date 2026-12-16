import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import AppStorageBreakdown from './AppStorageBreakdown';
import type { AppStorageUsageVM } from '../../../api/System/maintenanceService';
import { dataDriveHealth, measuredAgo, shareText, storageSummary } from './storageKinds';

const mocks = vi.hoisted(() => ({ getStorageUsage: vi.fn() }));
vi.mock('../../../api/System/maintenanceService', () => ({
    maintenanceService: { getStorageUsage: mocks.getStorageUsage },
}));

const GB = 1024 * 1024 * 1024;
const MB = 1024 * 1024;

const usage: AppStorageUsageVM = {
    measuredAt: new Date(Date.now() - 3 * 60_000).toISOString(),
    totalBytes: 10 * GB,
    fileBytes: 9 * GB,
    databaseBytes: GB,
    categories: [
        { kind: 'ScrubThumbnails', folder: '/app/data/video-thumbnails', files: 1200, bytes: 6 * GB },
        { kind: 'Artwork', folder: '/app/data/custom_artwork', files: 300, bytes: 3 * GB - 5 * MB },
        { kind: 'Database', folder: null, files: 0, bytes: GB },
        { kind: 'Logs', folder: '/app/data/logs', files: 1, bytes: 5 * MB },
        { kind: 'LiveTvBuffer', folder: '/transcode/timeshift', files: 0, bytes: 0 },
    ],
};

describe('AppStorageBreakdown', () => {
    beforeEach(() => {
        mocks.getStorageUsage.mockReset().mockResolvedValue(usage);
    });

    it('shows the total, when it was measured, and a row per kind with its folder, files and share', async () => {
        render(<AppStorageBreakdown serverId="s1" />);

        expect(await screen.findByText('10.0 GB')).toBeInTheDocument();
        expect(screen.getByText('Measured 3 minutes ago')).toBeInTheDocument();
        expect(mocks.getStorageUsage).toHaveBeenCalledWith(false, 's1');

        const thumbnails = screen.getByText('Scrub-bar thumbnails').closest('li');
        expect(thumbnails).not.toBeNull();
        if (!thumbnails) return;
        expect(within(thumbnails).getByText('/app/data/video-thumbnails')).toBeInTheDocument();
        expect(within(thumbnails).getByText('6.0 GB')).toBeInTheDocument();
        expect(within(thumbnails).getByText('1,200 files · 60%')).toBeInTheDocument();
        expect(screen.getByText('Posters & artwork')).toBeInTheDocument();
        expect(screen.getByText('Live TV buffer')).toBeInTheDocument();
    });

    it('marks the database as the database rather than as files', async () => {
        render(<AppStorageBreakdown />);

        const database = (await screen.findByText('Database')).closest('li');
        expect(database).not.toBeNull();
        if (!database) return;
        expect(within(database).getByText('PostgreSQL')).toBeInTheDocument();
        expect(within(database).getByText('database · 10%')).toBeInTheDocument();
    });

    it('draws one bar segment per kind that uses space, largest first', async () => {
        const { container } = render(<AppStorageBreakdown />);
        await screen.findByText('10.0 GB');

        const segments = Array.from(container.querySelectorAll('[aria-hidden="true"] > [data-kind]'));
        expect(segments.map(s => s.getAttribute('data-kind'))).toEqual(['ScrubThumbnails', 'Artwork', 'Database', 'Logs']);
        expect((segments[0] as HTMLElement).style.width).toBe('60%');
    });

    it('measures again when Refresh is pressed', async () => {
        render(<AppStorageBreakdown />);
        await screen.findByText('10.0 GB');
        mocks.getStorageUsage.mockResolvedValue({ ...usage, totalBytes: 11 * GB, measuredAt: new Date().toISOString() });

        fireEvent.click(screen.getByRole('button', { name: 'Refresh' }));

        expect(await screen.findByText('11.0 GB')).toBeInTheDocument();
        expect(screen.getByText('Measured just now')).toBeInTheDocument();
        expect(mocks.getStorageUsage).toHaveBeenLastCalledWith(true, undefined);
    });

    it('says so when the measurement fails', async () => {
        mocks.getStorageUsage.mockRejectedValue(new Error('boom'));
        render(<AppStorageBreakdown />);

        expect(await screen.findByRole('alert')).toHaveTextContent('couldn’t measure');
    });
});

describe('storage helpers', () => {
    const stats = { cpuUsagePercentage: 1, ramUsageGb: 1, diskTotalBytes: 1000 * GB, diskFreeBytes: 400 * GB, appStorageBytes: 48.2 * GB };

    it('words the Dashboard row as Vora’s total and the free space on its drive', () => {
        expect(storageSummary(stats)).toBe('48.2 GB · 400 GB free');
        expect(storageSummary({ ...stats, appStorageBytes: null })).toBe('Measuring… · 400 GB free');
        expect(storageSummary({ ...stats, diskTotalBytes: 0 })).toBe('48.2 GB');
    });

    it('judges the drive by its free space, not by how much of it Vora uses', () => {
        expect(dataDriveHealth({ ...stats, appStorageBytes: 990 * GB })).toEqual({ tone: 'ok', badge: 'Healthy' });
        expect(dataDriveHealth({ ...stats, diskFreeBytes: 140 * GB })).toEqual({ tone: 'warn', badge: 'Low' });
        expect(dataDriveHealth({ ...stats, diskFreeBytes: 40 * GB })).toEqual({ tone: 'error', badge: 'Critical' });
        expect(dataDriveHealth({ ...stats, diskTotalBytes: 0 })).toEqual({ tone: 'neutral', badge: 'Unknown' });
        expect(dataDriveHealth(null)).toEqual({ tone: 'neutral', badge: 'Loading' });
    });

    it('rounds shares and ages for reading', () => {
        expect(shareText(1, 10_000)).toBe('<0.1%');
        expect(shareText(250, 1000)).toBe('25%');
        expect(shareText(55, 1000)).toBe('5.5%');
        expect(measuredAgo(new Date(Date.now() - 61 * 60_000).toISOString(), Date.now())).toBe('Measured 1 hour ago');
    });
});
