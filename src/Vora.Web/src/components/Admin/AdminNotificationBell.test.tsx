import { expect, it, vi } from 'vitest';
import { act, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { AdminAlertEvent } from '../../api/System/adminNotificationService';
import AdminNotificationBell from './AdminNotificationBell';

const hub = vi.hoisted(() => ({ send: null as ((alert: AdminAlertEvent) => void) | null }));

vi.mock('../../hooks/useSignalREvent', () => ({
    useSignalREvent: (event: string, handler: (alert: AdminAlertEvent) => void) => { if (event === 'AdminAlert') hub.send = handler; },
}));
vi.mock('../../api/System/adminNotificationService', () => ({
    adminNotificationService: { getUnreadCount: async () => 0, getRecent: async () => [] },
}));

it('shows a new alert outside the top bar, whose glass would hold it at the top of the page', async () => {
    render(
        <MemoryRouter>
            <div data-vora-admin="" data-testid="admin"><header><AdminNotificationBell /></header></div>
        </MemoryRouter>,
    );

    await act(async () => hub.send?.({ title: 'Disk almost full', message: 'Free some space.', severity: 'Warning', timestamp: '2026-01-01T00:00:00Z' }));

    const alert = screen.getByText('Disk almost full');
    expect(alert.closest('header')).toBeNull();
    expect(screen.getByTestId('admin')).toContainElement(alert);
});
