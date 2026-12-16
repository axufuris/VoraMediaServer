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
    applicationBytes: 10 * GB,
    databaseBytes: 2 * GB,
    categories: [
        { kind: 'ScrubThumbnails', folder: '/app/data/video-thumbnails', files: 1200, bytes: 6 * GB },
        { kind: 'Artwork', folder: '/app/data/custom_artwork', files: 300, bytes: 3 * GB - 5 * MB },
        { kind: 'Backups', folder: '/app/data/backups', files: 2, bytes: GB },
        { kind: 'Logs', folder: '/app/data/logs', files: 1, bytes: 5 * MB },
        { kind: 'LiveTvBuffer', folder: '/transcode/timeshift', files: 0, bytes: 0 },
    ],
};

describe('AppStorageBreakdown', () => {
    beforeEach(() => {
        mocks.getStorageUsage.mockReset().mockResolvedValue(usage);
    });

    it('shows the application total, when it was measured, and a row per kind with its folder, files and share', async () => {
        render(<AppStorageBreakdown serverId="s1" />);

        expect(await screen.findByText('10.0 GB')).toBeInTheDocument();
        expect(screen.getByText('Application')).toBeInTheDocument();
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

    it('shows the database as a total of its own, apart from the files and their shares', async () => {
        const { container } = render(<AppStorageBreakdown />);

        await screen.findByText('10.0 GB');
        const database = container.querySelector('[data-total="PostgreSQL database"]');
        expect(database).toHaveTextContent('2.0 GB');
        expect(container.querySelectorAll('li')).toHaveLength(5);
        expect(screen.getByText('2 files · 10%')).toBeInTheDocument();
    });

    it('says the database size is unavailable when it could not be read', async () => {
        mocks.getStorageUsage.mockResolvedValue({ ...usage, databaseBytes: null });
        const { container } = render(<AppStorageBreakdown />);

        await screen.findByText('10.0 GB');
        expect(container.querySelector('[data-total="PostgreSQL database"]')).toHaveTextContent('Unavailable');
    });

    it('draws one bar segment per kind that uses space, largest first', async () => {
        const { container } = render(<AppStorageBreakdown />);
        await screen.findByText('10.0 GB');

        const segments = Array.from(container.querySelectorAll('[aria-hidden="true"] > [data-kind]'));
        expect(segments.map(s => s.getAttribute('data-kind'))).toEqual(['ScrubThumbnails', 'Artwork', 'Backups', 'Logs']);
        expect((segments[0] as HTMLElement).style.width).toBe('60%');
    });

    it('measures again when Refresh is pressed', async () => {
        render(<AppStorageBreakdown />);
        await screen.findByText('10.0 GB');
        mocks.getStorageUsage.mockResolvedValue({ ...usage, applicationBytes: 11 * GB, measuredAt: new Date().toISOString() });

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
    const stats = { cpuUsagePercentage: 1, ramUsageGb: 1, diskTotalBytes: 1000 * GB, diskFreeBytes: 400 * GB, appStorageBytes: 48.2 * GB, databaseBytes: 2 * GB };

    it('words the Dashboard row as the application and database totals and the free space on the drive', () => {
        expect(storageSummary(stats)).toBe('48.2 GB app · 2.0 GB database · 400 GB free');
        expect(storageSummary({ ...stats, appStorageBytes: null })).toBe('Measuring… · 2.0 GB database · 400 GB free');
        expect(storageSummary({ ...stats, databaseBytes: null, diskTotalBytes: 0 })).toBe('48.2 GB app');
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
