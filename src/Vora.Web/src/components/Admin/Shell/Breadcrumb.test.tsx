import { describe, it, expect, vi } from 'vitest';
import { render, screen, within } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import Breadcrumb from './Breadcrumb';

vi.mock('../../../api/Media/libraryService', () => ({ libraryService: { getLibraryById: () => Promise.resolve(null) } }));

const renderAt = (path: string, route = '/admin/*') => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path={route} element={<Breadcrumb />} />
        </Routes>
    </MemoryRouter>
);

describe('the admin breadcrumb for a page with tabs', () => {
    it.each([
        ['/admin/external-connections/api-keys', 'Webhooks & API Keys', '/admin/external-connections', 'API Keys'],
        ['/admin/history/music', 'History', '/admin/history', 'Music History'],
        ['/admin/users/sign-in', 'Users & Access', '/admin/users', 'Sign-in Providers'],
        ['/admin/scanning/markers', 'Scanning & Analysis', '/admin/scanning', 'Intros & Credits'],
    ])('names the page and the tab at %s', (path, page, pagePath, tab) => {
        renderAt(path);

        const trail = within(screen.getByRole('navigation', { name: 'Breadcrumb' }));
        expect(trail.getByRole('link', { name: 'Admin' })).toHaveAttribute('href', '/admin');
        expect(trail.getByRole('link', { name: page })).toHaveAttribute('href', pagePath);
        expect(trail.getByText(tab)).toBeInTheDocument();
        expect(trail.queryByRole('link', { name: tab })).not.toBeInTheDocument();
    });

    it('leaves the server out of the trail on the multi-server form', () => {
        renderAt('/admin/server/s1/external-connections/outgoing-webhooks', '/admin/server/:serverId/*');

        const trail = within(screen.getByRole('navigation', { name: 'Breadcrumb' }));
        expect(trail.getByRole('link', { name: 'Webhooks & API Keys' })).toHaveAttribute('href', '/admin/server/s1/external-connections');
        expect(trail.getByText('Outgoing Webhooks')).toBeInTheDocument();
        expect(trail.queryByText('S1')).not.toBeInTheDocument();
    });
});

describe('the admin breadcrumb for a page about one profile', () => {
    const profileId = '0b8f5b2a-4c1d-4e0a-9f3e-6d2c7a1b8e90';

    it('reads Admin, Users & Access, Profile, Client settings, without a link for the id', () => {
        renderAt(`/admin/users/${profileId}/client-settings`);

        const trail = within(screen.getByRole('navigation', { name: 'Breadcrumb' }));
        expect(trail.getByRole('link', { name: 'Users & Access' })).toHaveAttribute('href', '/admin/users');
        expect(trail.getByText('Profile')).toBeInTheDocument();
        expect(trail.queryByRole('link', { name: 'Profile' })).not.toBeInTheDocument();
        expect(trail.getByText('Client settings')).toBeInTheDocument();
        expect(trail.queryByText(profileId)).not.toBeInTheDocument();
    });

    it('keeps the multi-server form out of the trail', () => {
        renderAt(`/admin/server/s1/users/${profileId}/client-settings`, '/admin/server/:serverId/*');

        const trail = within(screen.getByRole('navigation', { name: 'Breadcrumb' }));
        expect(trail.getByRole('link', { name: 'Users & Access' })).toHaveAttribute('href', '/admin/server/s1/users');
        expect(trail.getByText('Client settings')).toBeInTheDocument();
    });
});
