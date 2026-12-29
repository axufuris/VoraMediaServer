import { describe, it, expect, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes, useLocation } from 'react-router-dom';
import SearchPalette from './SearchPalette';
import AdminShell from './AdminShell';
import { Modal } from '../../Common/Modal';
import { appRoot } from '../../../test/appRoot';

vi.mock('../../../api/System/pluginAdminService', () => ({ pluginAdminService: { getPlugins: () => Promise.resolve([]) } }));
vi.mock('./SidebarV2', () => ({ default: () => null }));
vi.mock('./TopAppBar', () => ({ default: () => null }));
vi.mock('../SetupGuide/SetupGuidePrompt', () => ({ default: () => null }));

const Where = () => <div data-testid="where">{useLocation().pathname}</div>;

const renderPalette = (path = '/admin') => render(
    <MemoryRouter initialEntries={[path]}>
        <Routes>
            <Route path="/admin/server/:serverId/*" element={<><SearchPalette isOpen onClose={() => { }} /><Where /></>} />
            <Route path="/admin/*" element={<><SearchPalette isOpen onClose={() => { }} /><Where /></>} />
        </Routes>
    </MemoryRouter>
);

const search = (text: string) => fireEvent.change(screen.getByPlaceholderText('Jump to an admin page…'), { target: { value: text } });

describe('the Cmd-K palette and External Connections', () => {
    it.each([
        ['external'],
        ['connections'],
        ['request servers'],
        ['webhooks'],
        ['webhook'],
        ['radarr'],
        ['sonarr'],
        ['lidarr'],
        ['integration'],
    ])('finds it for "%s"', text => {
        renderPalette();

        search(text);

        expect(screen.getByRole('button', { name: /External Connections/ })).toBeInTheDocument();
    });

    it('shows no Library Updates entry', () => {
        renderPalette();

        expect(screen.getByRole('button', { name: /External Connections/ })).toBeInTheDocument();
        expect(screen.queryByRole('button', { name: /Library Updates/ })).not.toBeInTheDocument();
    });

    it('no longer offers System Settings for "request servers"', () => {
        renderPalette();

        search('request servers');

        expect(screen.queryByRole('button', { name: /System Settings/ })).not.toBeInTheDocument();
    });

    it('opens the page, which then picks its default tab', () => {
        renderPalette();

        search('external');
        fireEvent.click(screen.getByRole('button', { name: /External Connections/ }));

        expect(screen.getByTestId('where')).toHaveTextContent('/admin/external-connections');
    });

    it('opens it under the server on the multi-server form', () => {
        renderPalette('/admin/server/s1');

        search('external');
        fireEvent.click(screen.getByRole('button', { name: /External Connections/ }));

        expect(screen.getByTestId('where')).toHaveTextContent('/admin/server/s1/external-connections');
    });
});

describe('the Cmd-K palette and the device defaults', () => {
    it.each([
        ['continue watching'],
        ['wide'],
        ['tiles'],
        ['trailers'],
        ['skip forward'],
        ['volume'],
        ['sounds'],
        ['bitrate'],
    ])('finds Client Defaults for "%s"', text => {
        renderPalette();

        search(text);

        expect(screen.getByRole('button', { name: /Client Defaults/ })).toBeInTheDocument();
    });
});

describe('the Cmd-K palette and Escape', () => {
    it('closes on Escape, and claims a held Escape without closing', () => {
        const onClose = vi.fn();
        render(
            <MemoryRouter initialEntries={['/admin']}>
                <SearchPalette isOpen onClose={onClose} />
            </MemoryRouter>
        );
        const field = screen.getByPlaceholderText('Jump to an admin page…');

        expect(fireEvent.keyDown(field, { key: 'Escape', repeat: true })).toBe(false);
        expect(onClose).not.toHaveBeenCalled();

        fireEvent.keyDown(field, { key: 'Escape' });
        expect(onClose).toHaveBeenCalledOnce();
    });
});

describe('the Cmd-K palette over an admin modal', () => {
    it('takes focus and the typing, and Escape closes the palette only, giving focus back to the modal', async () => {
        const closeModal = vi.fn();
        render(
            <MemoryRouter initialEntries={['/admin']}>
                <Routes>
                    <Route path="/admin" element={<AdminShell />}>
                        <Route index element={<Modal isOpen surface="light" onClose={closeModal}><input aria-label="Name" /></Modal>} />
                    </Route>
                </Routes>
            </MemoryRouter>,
            { container: appRoot() }
        );
        const name = screen.getByLabelText('Name');
        act(() => { name.focus(); });

        fireEvent.keyDown(name, { key: 'k', ctrlKey: true });
        await act(async () => { });
        const field = screen.getByPlaceholderText('Jump to an admin page…');
        expect(field).toHaveFocus();

        await userEvent.type(field, 'logs');
        expect(field).toHaveValue('logs');
        expect(name).toHaveValue('');

        await userEvent.keyboard('{Escape}');
        expect(screen.queryByPlaceholderText('Jump to an admin page…')).not.toBeInTheDocument();
        expect(closeModal).not.toHaveBeenCalled();
        expect(name).toHaveFocus();

        await userEvent.keyboard('{Escape}');
        expect(closeModal).toHaveBeenCalledOnce();
    });
});
