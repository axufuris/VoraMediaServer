import { describe, it, expect, vi, beforeEach } from 'vitest';
import { fireEvent, render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import SidebarV2 from './SidebarV2';

const pending = vi.hoisted(() => ({ value: 0 }));

vi.mock('../../../hooks/usePendingRequestCount', () => ({ usePendingRequestCount: () => pending.value }));
vi.mock('../../../api/System/pluginAdminService', () => ({ pluginAdminService: { getPlugins: () => Promise.resolve([]) } }));
vi.mock('./ServerVersionBadge', () => ({ default: () => null }));

const renderAt = (path = '/admin') => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/admin/server/:serverId/*" element={<SidebarV2 />} />
            <Route path="/admin/*" element={<SidebarV2 />} />
        </Routes>
    </MemoryRouter>
);

const group = (name: string) => screen.getByRole('button', { name: new RegExp(`^${name}`) });

describe('the admin sidebar', () => {
    beforeEach(() => {
        pending.value = 0;
        localStorage.clear();
    });

    it('opens Overview and the group of the page you are on', () => {
        renderAt('/admin/plugins');

        expect(group('Overview')).toHaveAttribute('aria-expanded', 'true');
        expect(group('Server')).toHaveAttribute('aria-expanded', 'true');
        expect(group('Media')).toHaveAttribute('aria-expanded', 'false');
        expect(screen.queryByRole('link', { name: 'Libraries' })).not.toBeInTheDocument();
        expect(screen.getByRole('link', { name: 'Plugins' })).toHaveAttribute('aria-current', 'page');
        expect(screen.getByRole('link', { name: 'Settings' })).not.toHaveAttribute('aria-current');
    });

    it('opens and closes a group, and remembers it', () => {
        const { unmount } = renderAt();

        fireEvent.click(group('Media'));
        fireEvent.click(group('Overview'));

        expect(screen.getByRole('link', { name: 'Libraries' })).toBeInTheDocument();
        expect(screen.queryByRole('link', { name: 'Dashboard' })).not.toBeInTheDocument();
        unmount();

        renderAt('/admin/plugins');

        expect(group('Media')).toHaveAttribute('aria-expanded', 'true');
        expect(group('Overview')).toHaveAttribute('aria-expanded', 'false');
    });

    it.each(['not json', '{"a":1}', '5'])('starts over from an unreadable choice, %s', saved => {
        localStorage.setItem('admin_nav_open_groups', saved);

        renderAt('/admin/plugins');

        expect(group('Overview')).toHaveAttribute('aria-expanded', 'true');
        expect(group('People')).toHaveAttribute('aria-expanded', 'false');
    });

    it('keeps the page highlighted on every one of its tabs, and under a server', () => {
        renderAt('/admin/server/s1/external-connections/api-keys');

        const link = screen.getByRole('link', { name: 'Webhooks & API Keys' });
        expect(link).toHaveAttribute('aria-current', 'page');
        expect(link).toHaveAttribute('href', '/admin/server/s1/external-connections');
    });

    it('puts a red count on Requests while requests are waiting, and on nothing else', () => {
        pending.value = 9;
        renderAt();

        const badge = within(screen.getByRole('link', { name: /Requests/ })).getByLabelText('9 pending');

        expect(badge).toHaveTextContent('9');
        expect(badge.className).toContain('--vora-danger-500');
        expect(screen.getAllByLabelText(/pending/)).toHaveLength(1);
    });

    it('moves the count to the Overview heading while that group is closed', () => {
        pending.value = 150;
        renderAt();

        fireEvent.click(group('Overview'));

        expect(within(group('Overview')).getByLabelText('150 pending')).toHaveTextContent('99+');
    });

    it('draws no count when none is waiting', () => {
        renderAt();

        expect(screen.queryByLabelText(/pending/)).not.toBeInTheDocument();
    });
});
