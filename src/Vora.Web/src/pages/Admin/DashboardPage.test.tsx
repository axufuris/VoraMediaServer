import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes, RouterProvider, createMemoryRouter } from 'react-router-dom';
import DashboardPage from './DashboardPage';
import { AxiosError, AxiosHeaders } from 'axios';
import type { NowPlayingSession, SystemStats } from '../../api/Streaming/streamingAdminService';

const GB = 1024 * 1024 * 1024;

const mocks = vi.hoisted(() => ({
    getSystemStats: vi.fn(),
    getStorageUsage: vi.fn(),
    getNowPlaying: vi.fn(),
    getNow: vi.fn(),
    sendCommand: vi.fn(),
    alert: vi.fn(),
    prompt: vi.fn(),
}));

vi.mock('../../api/Streaming/streamingAdminService', () => ({
    streamingAdminService: {
        getNowPlaying: mocks.getNowPlaying,
        getSystemStats: mocks.getSystemStats,
        sendCommand: mocks.sendCommand,
    },
}));
vi.mock('../../api/Books/readingActivityService', () => ({ readingActivityService: { getNow: mocks.getNow } }));
vi.mock('../../api/System/maintenanceService', () => ({
    maintenanceService: { getStorageUsage: mocks.getStorageUsage },
}));
vi.mock('../../api/System/adminNotificationService', () => ({
    adminNotificationService: { getRecent: () => Promise.resolve([]), markRead: () => Promise.resolve(), clearAll: () => Promise.resolve() },
}));
vi.mock('../../api/Media/libraryService', () => ({ libraryService: { getLibraries: () => Promise.resolve([]) } }));
vi.mock('../../api/System/pluginAdminService', () => ({ pluginAdminService: { getPlugins: () => Promise.resolve([]) } }));
vi.mock('../../components/Admin/SetupGuide/SetupGuideBanner', () => ({ default: () => null }));
vi.mock('../../dialogs', () => ({ useDialog: () => ({ confirm: vi.fn(), alert: mocks.alert, prompt: mocks.prompt }) }));

const stats: SystemStats = {
    cpuUsagePercentage: 12,
    ramUsageGb: 1.5,
    diskTotalBytes: 2000 * GB,
    diskFreeBytes: 1200 * GB,
    appStorageBytes: 48.2 * GB,
    databaseBytes: 2 * GB,
    appStorageMeasuredAt: '2026-12-15T12:00:00Z',
};

const renderPage = () => render(
    <MemoryRouter initialEntries={['/admin/server/s1']}>
        <Routes>
            <Route path="/admin/server/:serverId" element={<DashboardPage />} />
        </Routes>
    </MemoryRouter>
);

describe('Dashboard storage row', () => {
    beforeEach(() => {
        mocks.getNowPlaying.mockReset().mockResolvedValue([]);
        mocks.getNow.mockReset().mockResolvedValue([]);
        mocks.sendCommand.mockReset().mockResolvedValue(undefined);
        mocks.getSystemStats.mockReset().mockResolvedValue(stats);
        mocks.getStorageUsage.mockReset().mockResolvedValue({
            measuredAt: new Date().toISOString(),
            applicationBytes: 48.2 * GB,
            databaseBytes: 2 * GB,
            categories: [
                { kind: 'ScrubThumbnails', folder: '/app/data/video-thumbnails', files: 900, bytes: 48.2 * GB },
            ],
        });
    });
    afterEach(cleanup);

    it('shows the application and database totals and the free space on the drive, healthy while it has room', async () => {
        renderPage();

        const row = await screen.findByRole('button', { name: /Storage/ });
        await waitFor(() => expect(row).toHaveTextContent('48.2 GB app · 2.0 GB database · 1.2 TB free'));
        expect(row).toHaveTextContent('Healthy');
        expect(row).toHaveAttribute('aria-expanded', 'false');
    });

    it('is low when the drive is nearly full, however little Vora itself uses', async () => {
        mocks.getSystemStats.mockResolvedValue({ ...stats, appStorageBytes: GB, diskFreeBytes: 60 * GB });
        renderPage();

        const row = await screen.findByRole('button', { name: /Storage/ });
        await waitFor(() => expect(row).toHaveTextContent('Critical'));
    });

    it('fetches the breakdown only when it is opened, and links to the Storage settings', async () => {
        renderPage();
        const row = await screen.findByRole('button', { name: /Storage/ });
        await waitFor(() => expect(row).toHaveTextContent('48.2 GB'));
        expect(mocks.getStorageUsage).not.toHaveBeenCalled();

        fireEvent.click(row);

        expect(row).toHaveAttribute('aria-expanded', 'true');
        expect(await screen.findByText('Scrub-bar thumbnails')).toBeInTheDocument();
        expect(mocks.getStorageUsage).toHaveBeenCalledTimes(1);
        expect(mocks.getStorageUsage).toHaveBeenCalledWith(false, 's1');
        expect(screen.getByRole('link', { name: /Storage settings/ })).toHaveAttribute('href', '/admin/server/s1/settings/storage');

        fireEvent.click(row);

        expect(screen.queryByText('Scrub-bar thumbnails')).toBeNull();
        expect(mocks.getStorageUsage).toHaveBeenCalledTimes(1);
    });

    it('shows the memory of the server and of PostgreSQL in System Health', async () => {
        mocks.getSystemStats.mockResolvedValue({ ...stats, serverMemoryBytes: 1.5 * GB, serverMemorySource: 'Container', databaseMemoryBytes: 0.5 * GB, databaseMemorySource: 'Container', totalMemoryBytes: 32 * GB });
        renderPage();

        expect(await screen.findByText('Server 1.5 GB · PostgreSQL 512 MB · 32.0 GB total')).toBeInTheDocument();
    });

    it('says it is measuring before the first measurement is in', async () => {
        mocks.getSystemStats.mockResolvedValue({ ...stats, appStorageBytes: null });
        renderPage();

        const row = await screen.findByRole('button', { name: /Storage/ });
        await waitFor(() => expect(row).toHaveTextContent('Measuring… · 2.0 GB database · 1.2 TB free'));
    });
});

describe('Dashboard stopping a stream', () => {
    const session: NowPlayingSession = {
        sessionId: 'sess-1', mediaId: 'm-1', title: 'Arrival', durationSeconds: 6000, clientName: 'Vora Web', deviceName: 'Edge',
        deviceType: 'Browser', ipAddress: '192.168.0.20', strategy: 'DirectPlay', videoStrategy: 'DirectPlay', audioStrategy: 'DirectPlay',
        subtitleStrategy: 'None', container: 'mp4', videoCodec: 'h264', audioCodec: 'aac', targetAudioChannels: 2, quality: 'Original',
        bandwidthKbps: 8000, currentPosition: 600, isPaused: false, userName: 'Andy',
    };

    beforeEach(() => {
        mocks.getSystemStats.mockReset().mockResolvedValue(stats);
        mocks.getStorageUsage.mockReset();
        mocks.getNowPlaying.mockReset().mockResolvedValueOnce([session]).mockResolvedValue([]);
        mocks.sendCommand.mockReset();
        mocks.alert.mockReset().mockResolvedValue(undefined);
        mocks.prompt.mockReset().mockResolvedValue('');
    });
    afterEach(cleanup);

    it('treats a stream that already ended as stopped: no error, and the list is read again', async () => {
        mocks.sendCommand.mockRejectedValue(new AxiosError('Not Found', 'ERR_BAD_REQUEST', undefined, undefined, { status: 404, statusText: 'Not Found', data: {}, headers: {}, config: { headers: new AxiosHeaders() } }));
        renderPage();

        fireEvent.click(await screen.findByTitle('Terminate'));

        await waitFor(() => expect(mocks.sendCommand).toHaveBeenCalledWith('sess-1', 'stop', '', 's1'));
        await waitFor(() => expect(screen.queryByText('Arrival')).toBeNull());
        expect(mocks.alert).not.toHaveBeenCalled();
    });

    it('still says so when stopping fails for another reason', async () => {
        mocks.sendCommand.mockRejectedValue(new AxiosError('Server Error', 'ERR_BAD_RESPONSE', undefined, undefined, { status: 500, statusText: 'Server Error', data: {}, headers: {}, config: { headers: new AxiosHeaders() } }));
        renderPage();

        fireEvent.click(await screen.findByTitle('Terminate'));

        await waitFor(() => expect(mocks.alert).toHaveBeenCalledWith('Failed to terminate stream.'));
    });

    it('drops a refresh that comes back after the page moved to another server', async () => {
        let answerRefresh: (sessions: NowPlayingSession[]) => void = () => undefined;
        const lateRefresh = new Promise<NowPlayingSession[]>(resolve => { answerRefresh = resolve; });
        let s1Calls = 0;
        mocks.getNowPlaying.mockReset().mockImplementation((serverId?: string) => {
            if (serverId !== 's1') return Promise.resolve([]);
            s1Calls += 1;
            return s1Calls === 1 ? Promise.resolve([session]) : lateRefresh;
        });
        mocks.sendCommand.mockResolvedValue(undefined);
        const router = createMemoryRouter([{ path: '/admin/server/:serverId', element: <DashboardPage /> }], { initialEntries: ['/admin/server/s1'] });
        render(<RouterProvider router={router} />);

        fireEvent.click(await screen.findByTitle('Terminate'));
        await waitFor(() => expect(s1Calls).toBe(2));
        await act(() => router.navigate('/admin/server/s2'));
        await waitFor(() => expect(mocks.getNowPlaying).toHaveBeenCalledWith('s2'));
        await waitFor(() => expect(screen.queryByText('Arrival')).toBeNull());
        await act(async () => {
            answerRefresh([session]);
            await lateRefresh;
        });

        expect(screen.queryByText('Arrival')).toBeNull();
    });
});

describe('Who is reading', () => {
    beforeEach(() => {
        mocks.getNowPlaying.mockReset().mockResolvedValue([]);
        mocks.getSystemStats.mockReset().mockResolvedValue(stats);
    });
    afterEach(cleanup);

    it('stands beside the streams and counts on its own', async () => {
        mocks.getNow.mockReset().mockResolvedValue([{ itemId: 'b1', kind: 'EBook', title: 'Salt', profileId: 'p1', userName: 'Sam', progress: 0.4, isReadAlong: false, lastActiveAt: new Date().toISOString() }]);
        renderPage();

        expect(await screen.findByTestId('reading-now')).toHaveTextContent('Salt');
        expect(screen.getByText('1 with a book or comic')).toBeInTheDocument();
        expect(screen.queryByText('Quiet right now')).toBeNull();
        expect(mocks.getNow).toHaveBeenCalledWith('s1');
    });

    it('leaves the rest of the page alone on a server that does not know it', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => undefined);
        mocks.getNow.mockReset().mockRejectedValue(new Error('404'));
        renderPage();

        expect(await screen.findByText('Quiet right now')).toBeInTheDocument();
        await waitFor(() => expect(screen.getByRole('button', { name: /Storage/ })).toHaveTextContent('48.2 GB'));
    });
});
