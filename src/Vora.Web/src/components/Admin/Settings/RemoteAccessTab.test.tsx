import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import RemoteAccessTab from './RemoteAccessTab';
import { homeAddressBeside, isTailscaleAddress, summarizeRemoteAccess } from './remoteAccessSummary';
import type { RemoteAccessStatus } from '../../../api/System/remoteAccessService';
import type { ServerSettings } from '../../../api/System/systemSettingsAdminService';

const mocks = vi.hoisted(() => ({ getSettings: vi.fn(), updateSettings: vi.fn(), getStatus: vi.fn(), updateStatus: vi.fn() }));
vi.mock('../../../api/System/systemSettingsAdminService', () => ({
    systemSettingsAdminService: { getServerSettings: mocks.getSettings, updateServerSettings: mocks.updateSettings },
}));
vi.mock('../../../api/System/remoteAccessService', () => ({
    remoteAccessService: { getRemoteAccessStatus: mocks.getStatus, updateRemoteAccess: mocks.updateStatus },
}));

const TAILSCALE = 'https://mediaserver.tail5af919.ts.net';

const status = (overrides: Partial<RemoteAccessStatus> = {}): RemoteAccessStatus => ({
    isEnabled: true, upnpSupported: false, localIp: '172.20.0.3', localPort: 8080, publicIp: '98.51.154.181', publicPort: 32080,
    manuallySpecifyPort: false, externalUrl: null, reachable: false, accessUrl: '', errorMessage: '', reachabilityProblem: null,
    ...overrides,
});

describe('remoteAccessSummary', () => {
    it('recognises Tailscale addresses with or without a scheme', () => {
        expect(isTailscaleAddress(TAILSCALE)).toBe(true);
        expect(isTailscaleAddress('mediaserver.tail5af919.ts.net')).toBe(true);
        expect(isTailscaleAddress('https://vora.example.com')).toBe(false);
        expect(isTailscaleAddress('https://ts.net.example.com')).toBe(false);
        expect(isTailscaleAddress(null)).toBe(false);
    });

    it('offers the page address as the home address unless it is the public one', () => {
        expect(homeAddressBeside(TAILSCALE, 'http://10.0.0.18:8080')).toBe('http://10.0.0.18:8080');
        expect(homeAddressBeside(TAILSCALE, TAILSCALE)).toBeNull();
    });

    it('treats an untestable Tailscale address as information, not a warning', () => {
        const summary = summarizeRemoteAccess(status({ externalUrl: TAILSCALE, accessUrl: TAILSCALE, reachabilityProblem: 'resolves to 100.101.102.103' }), 'http://10.0.0.18:8080');

        expect(summary.tone).toBe('info');
        expect(summary.title).toBe('Using Tailscale');
        expect(summary.detail).toContain('At home, devices can keep using http://10.0.0.18:8080');
        expect(summary.reason).toBe('resolves to 100.101.102.103');
    });

    it('still warns about another proxy the server could not reach', () => {
        const summary = summarizeRemoteAccess(status({ externalUrl: 'https://vora.example.com' }), null);

        expect(summary.tone).toBe('warn');
        expect(summary.title).toBe("Couldn't check your public address");
    });

    it('reports a reachable address as accessible', () => {
        expect(summarizeRemoteAccess(status({ externalUrl: TAILSCALE, accessUrl: TAILSCALE, reachable: true }), null).tone).toBe('ok');
    });
});

describe('RemoteAccessTab', () => {
    beforeEach(() => {
        mocks.getSettings.mockReset().mockResolvedValue({ internetUploadSpeedMbps: 0, maxRemoteStreamBitrateMbps: 0 } as ServerSettings);
        mocks.updateSettings.mockReset().mockResolvedValue(undefined);
        mocks.getStatus.mockReset();
        mocks.updateStatus.mockReset();
    });

    it('shows the Tailscale route and the reason instead of a router path and port settings', async () => {
        mocks.getStatus.mockResolvedValue(status({ externalUrl: TAILSCALE, accessUrl: TAILSCALE, reachabilityProblem: 'mediaserver.tail5af919.ts.net resolves to 100.101.102.103 inside the server.' }));
        render(<RemoteAccessTab showModal={vi.fn()} />);

        expect(await screen.findByRole('heading', { name: /Using Tailscale/ })).toBeInTheDocument();
        expect(screen.getByText('What the server saw: mediaserver.tail5af919.ts.net resolves to 100.101.102.103 inside the server.')).toBeInTheDocument();
        expect(screen.getByText('Tailscale')).toBeInTheDocument();
        expect(screen.queryByText('98.51.154.181:32080')).toBeNull();
        expect(screen.queryByText('Manually specify public port')).toBeNull();
    });

    it('brings the port settings back once the public address is cleared', async () => {
        mocks.getStatus.mockResolvedValue(status({ externalUrl: TAILSCALE, accessUrl: TAILSCALE }));
        render(<RemoteAccessTab showModal={vi.fn()} />);

        fireEvent.change(await screen.findByPlaceholderText('https://vora.example.com'), { target: { value: '' } });

        expect(screen.getByText('Manually specify public port')).toBeInTheDocument();
    });

    it("passes the server's reason to the error dialog when applying fails", async () => {
        const showModal = vi.fn();
        mocks.getStatus.mockResolvedValue(status());
        mocks.updateStatus.mockRejectedValue(new Error('Network Error'));
        render(<RemoteAccessTab showModal={showModal} />);

        fireEvent.click(await screen.findByRole('button', { name: 'Apply settings' }));

        await vi.waitFor(() => expect(showModal).toHaveBeenCalledWith('Error', 'Failed to apply remote access settings: Network Error', true));
    });
});
