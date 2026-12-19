import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import InvitationsPanel from './InvitationsPanel';
import type { Invitation } from '../../../api/Auth/invitationsAdminService';

const mocks = vi.hoisted(() => ({
    list: vi.fn(),
    setExpiry: vi.fn(),
    revoke: vi.fn(),
    create: vi.fn(),
    getSetupStatus: vi.fn(),
    confirm: vi.fn(),
    alert: vi.fn(),
}));

vi.mock('../../../api/Auth/invitationsAdminService', () => ({
    invitationsAdminService: { list: mocks.list, setExpiry: mocks.setExpiry, revoke: mocks.revoke, create: mocks.create },
}));
vi.mock('../../../api/Auth/authService', () => ({ authService: { getSetupStatus: mocks.getSetupStatus } }));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: mocks.alert }) }));

const invitation: Invitation = {
    id: 'inv-1',
    email: 'friend@example.com',
    createdAt: '2026-12-17T20:23:32Z',
    expiresAt: '2026-12-24T20:23:32Z',
    invitedByUserId: null,
    accessTemplateId: null,
};

describe('InvitationsPanel', () => {
    beforeEach(() => {
        vi.clearAllMocks();
        mocks.list.mockResolvedValue([invitation]);
        mocks.getSetupStatus.mockResolvedValue({ emailEnabled: true });
        mocks.setExpiry.mockResolvedValue({ ...invitation, expiresAt: '2027-01-17T20:23:32Z' });
    });

    it('extends an invitation by the days picked and reloads the list', async () => {
        render(<InvitationsPanel templates={[]} serverId="s1" />);

        fireEvent.click(await screen.findByRole('button', { name: 'Extend' }));
        expect(screen.getByText(/The link already sent keeps working/)).toBeTruthy();
        fireEvent.change(screen.getByLabelText('Expires in (days from now)'), { target: { value: '30' } });
        fireEvent.click(screen.getAllByRole('button', { name: 'Extend' }).at(-1) as HTMLElement);

        await waitFor(() => expect(mocks.setExpiry).toHaveBeenCalledWith('inv-1', 30, 's1'));
        await waitFor(() => expect(mocks.list).toHaveBeenCalledTimes(2));
    });

    it('keeps the days within the limit the server takes', async () => {
        render(<InvitationsPanel templates={[]} />);

        fireEvent.click(await screen.findByRole('button', { name: 'Extend' }));
        fireEvent.change(screen.getByLabelText('Expires in (days from now)'), { target: { value: '500' } });
        fireEvent.click(screen.getAllByRole('button', { name: 'Extend' }).at(-1) as HTMLElement);

        await waitFor(() => expect(mocks.setExpiry).toHaveBeenCalledWith('inv-1', 60, undefined));
    });

    it('says so when the invitation could not be extended', async () => {
        mocks.setExpiry.mockRejectedValue(new Error('gone'));
        render(<InvitationsPanel templates={[]} />);

        fireEvent.click(await screen.findByRole('button', { name: 'Extend' }));
        fireEvent.click(screen.getAllByRole('button', { name: 'Extend' }).at(-1) as HTMLElement);

        await waitFor(() => expect(mocks.alert).toHaveBeenCalledWith({ title: 'Error', message: 'Failed to extend the invitation.' }));
    });
});
