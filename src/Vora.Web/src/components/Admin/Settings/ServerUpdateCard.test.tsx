import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import ServerUpdateCard from './ServerUpdateCard';
import type { ServerUpdateApplyVM, ServerUpdateStatusVM } from '../../../api/System/serverUpdateService';

const mocks = vi.hoisted(() => ({ getStatus: vi.fn(), check: vi.fn(), apply: vi.fn(), confirm: vi.fn() }));
vi.mock('../../../api/System/serverUpdateService', () => ({
    serverUpdateService: { getStatus: mocks.getStatus, check: mocks.check, apply: mocks.apply },
}));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: vi.fn() }) }));
vi.mock('../../../hooks/useSignalREvent', () => ({ useSignalREvent: vi.fn() }));

const status = (changes: Partial<ServerUpdateStatusVM> = {}): ServerUpdateStatusVM => ({
    currentVersion: '1.5.0',
    availableVersion: '1.6.0',
    releasePage: 'https://github.com/axufuris/VoraMediaServer/releases/tag/v1.6.0',
    checkedAt: '2026-12-16T20:00:00Z',
    bundledDatabase: true,
    updating: false,
    updateLogFolder: 'C:\\Windows\\SystemTemp\\VoraUpdate',
    ...changes,
});

const answer = (outcome: ServerUpdateApplyVM['outcome'], changes: Partial<ServerUpdateApplyVM> = {}): ServerUpdateApplyVM => ({
    outcome, activeStreams: 0, recordings: 0, runningTasks: 0, status: status({ updating: outcome === 'Started', stage: 'Getting ready' }), ...changes,
});

describe('ServerUpdateCard', () => {
    beforeEach(() => {
        mocks.getStatus.mockReset().mockResolvedValue(status());
        mocks.check.mockReset();
        mocks.apply.mockReset();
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
});
