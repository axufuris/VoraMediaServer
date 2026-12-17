import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import ServerUpdateCard from './ServerUpdateCard';
import type { ServerUpdateApplyVM, ServerUpdateStatusVM } from '../../../api/System/serverUpdateService';

const mocks = vi.hoisted(() => ({ getStatus: vi.fn(), check: vi.fn(), apply: vi.fn(), saveAutomatic: vi.fn(), confirm: vi.fn(), alert: vi.fn() }));
vi.mock('../../../api/System/serverUpdateService', () => ({
    serverUpdateService: { getStatus: mocks.getStatus, check: mocks.check, apply: mocks.apply, saveAutomatic: mocks.saveAutomatic },
}));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: mocks.alert }) }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: vi.fn() }));

const status = (changes: Partial<ServerUpdateStatusVM> = {}): ServerUpdateStatusVM => ({
    currentVersion: '1.5.0',
    availableVersion: '1.6.0',
    releasePage: 'https://github.com/axufuris/VoraMediaServer/releases/tag/v1.6.0',
    checkedAt: '2026-12-16T20:00:00Z',
    bundledDatabase: true,
    updating: false,
    updateLogFolder: 'C:\\Windows\\SystemTemp\\VoraUpdate',
    automatic: { enabled: false, windowStart: '03:00', windowEnd: '05:00' },
    ...changes,
});

const answer = (outcome: ServerUpdateApplyVM['outcome'], changes: Partial<ServerUpdateApplyVM> = {}): ServerUpdateApplyVM => ({
    outcome, activeStreams: 0, liveTvSessions: 0, recordings: 0, runningTasks: 0, status: status({ updating: outcome === 'Started', stage: 'Getting ready' }), ...changes,
});

describe('ServerUpdateCard', () => {
    beforeEach(() => {
        mocks.getStatus.mockReset().mockResolvedValue(status());
        mocks.check.mockReset();
        mocks.apply.mockReset();
        mocks.saveAutomatic.mockReset();
        mocks.alert.mockReset();
        mocks.confirm.mockReset().mockResolvedValue(true);
    });

    it('draws nothing on a server that cannot update itself', async () => {
        mocks.getStatus.mockResolvedValue(null);
        const { container } = render(<ServerUpdateCard />);

        await waitFor(() => expect(mocks.getStatus).toHaveBeenCalled());
        expect(container).toBeEmptyDOMElement();
    });

    it('offers the newer version with what is new', async () => {
        render(<ServerUpdateCard />);

        expect(await screen.findByText('Vora 1.6.0 is available.')).toBeInTheDocument();
        expect(screen.getByRole('link', { name: "What's new" })).toHaveAttribute('href', 'https://github.com/axufuris/VoraMediaServer/releases/tag/v1.6.0');
        expect(screen.getByRole('button', { name: 'Update to 1.6.0' })).toBeEnabled();
    });

    it('asks again when something is playing, and updates only once confirmed', async () => {
        mocks.apply
            .mockResolvedValueOnce(answer('Busy', { activeStreams: 1, runningTasks: 2, status: status() }))
            .mockResolvedValueOnce(answer('Started'));
        render(<ServerUpdateCard />);

        fireEvent.click(await screen.findByRole('button', { name: 'Update to 1.6.0' }));

        expect(await screen.findByText('Getting ready…')).toBeInTheDocument();
        expect(mocks.apply.mock.calls).toEqual([[false, undefined], [true, undefined]]);
        expect(mocks.confirm.mock.calls[1][0].message).toBe(
            '1 stream is playing, 2 tasks are running. Updating stops them while Vora restarts, which takes a few minutes. Update now?');
    });

    it('stays put when the admin declines the busy warning', async () => {
        mocks.apply.mockResolvedValueOnce(answer('Busy', { recordings: 1, status: status() }));
        mocks.confirm.mockResolvedValueOnce(true).mockResolvedValueOnce(false);
        render(<ServerUpdateCard />);

        fireEvent.click(await screen.findByRole('button', { name: 'Update to 1.6.0' }));

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledTimes(2));
        expect(mocks.apply).toHaveBeenCalledTimes(1);
        expect(screen.getByRole('button', { name: 'Update to 1.6.0' })).toBeEnabled();
    });

    it('says when the last update did not reach its version, and where its log is', async () => {
        mocks.getStatus.mockResolvedValue(status({
            availableVersion: '1.6.0',
            lastAttempt: { from: '1.5.0', to: '1.6.0', at: '2026-12-16T20:00:00Z', succeeded: false },
        }));
        render(<ServerUpdateCard />);

        expect(await screen.findByText(/did not finish\. Its log is in C:\\Windows\\SystemTemp\\VoraUpdate\./)).toBeInTheDocument();
    });

    it('counts open Live TV sessions as busy', async () => {
        mocks.apply
            .mockResolvedValueOnce(answer('Busy', { liveTvSessions: 2, status: status() }))
            .mockResolvedValueOnce(answer('Started'));
        render(<ServerUpdateCard />);

        fireEvent.click(await screen.findByRole('button', { name: 'Update to 1.6.0' }));

        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledTimes(2));
        expect(mocks.confirm.mock.calls[1][0].message).toBe(
            '2 Live TV sessions are open. Updating stops them while Vora restarts, which takes a few minutes. Update now?');
    });

    it('starts with automatic updates off and the window greyed out', async () => {
        render(<ServerUpdateCard />);

        const toggle = await screen.findByRole('checkbox', { name: 'Install updates automatically' });
        expect(toggle).not.toBeChecked();
        expect(screen.getByLabelText('Between')).toHaveValue('03:00');
        expect(screen.getByLabelText('Between')).toBeDisabled();
        expect(screen.getByLabelText('And')).toHaveValue('05:00');
        expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument();
        expect(screen.queryByText(/Installs automatically between/)).not.toBeInTheDocument();
    });

    it('turns automatic updates on with the window the admin picked and says when it installs', async () => {
        mocks.saveAutomatic.mockResolvedValue(status({ automatic: { enabled: true, windowStart: '02:30', windowEnd: '04:00' } }));
        render(<ServerUpdateCard serverId="server-1" />);

        fireEvent.click(await screen.findByRole('checkbox', { name: 'Install updates automatically' }));
        fireEvent.change(screen.getByLabelText('Between'), { target: { value: '02:30' } });
        fireEvent.change(screen.getByLabelText('And'), { target: { value: '04:00' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        expect(await screen.findByText('Installs automatically between 02:30 and 04:00 when nothing is playing or recording.')).toBeInTheDocument();
        expect(mocks.saveAutomatic).toHaveBeenCalledWith({ enabled: true, windowStart: '02:30', windowEnd: '04:00' }, 'server-1');
        expect(screen.getByRole('checkbox', { name: 'Install updates automatically' })).toBeChecked();
        expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument();
    });

    it('will not save a window that starts and ends at the same time', async () => {
        mocks.getStatus.mockResolvedValue(status({ automatic: { enabled: true, windowStart: '03:00', windowEnd: '05:00' } }));
        render(<ServerUpdateCard />);

        fireEvent.change(await screen.findByLabelText('And'), { target: { value: '03:00' } });

        expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled();
        expect(screen.getByText('The window cannot start and end at the same time.')).toBeInTheDocument();
    });

    it('says so when the server refuses the settings', async () => {
        mocks.saveAutomatic.mockRejectedValue(new Error('refused'));
        render(<ServerUpdateCard />);

        fireEvent.click(await screen.findByRole('checkbox', { name: 'Install updates automatically' }));
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(mocks.alert).toHaveBeenCalledTimes(1));
        expect(mocks.alert.mock.calls[0][0].title).toBe('Automatic updates were not saved');
    });

    it('shows why the last automatic update failed', async () => {
        mocks.getStatus.mockResolvedValue(status({
            automatic: {
                enabled: true, windowStart: '03:00', windowEnd: '05:00',
                lastAttempt: { version: '1.6.0', at: '2026-12-17T09:30:00Z', outcome: 'Failed', failure: 'The download was refused: wrong size' },
            },
        }));
        render(<ServerUpdateCard />);

        expect(await screen.findByText(/The automatic update to 1\.6\.0 on .* did not finish: The download was refused: wrong size\. It is not tried again automatically; Update tries it now\./))
            .toBeInTheDocument();
    });

    it('says when an update was installed automatically', async () => {
        mocks.getStatus.mockResolvedValue(status({
            availableVersion: null,
            currentVersion: '1.6.0',
            automatic: { enabled: true, windowStart: '03:00', windowEnd: '05:00', lastAttempt: { version: '1.6.0', at: '2026-12-17T09:30:00Z', outcome: 'Installed' } },
        }));
        render(<ServerUpdateCard />);

        expect(await screen.findByText(/^Vora 1\.6\.0 was installed automatically on /)).toBeInTheDocument();
    });
});
