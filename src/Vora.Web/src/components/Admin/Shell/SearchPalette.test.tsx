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

const search = (text: string) => fireEvent.change(screen.getByPlaceholderText('Find a page or a setting…'), { target: { value: text } });

describe('the Cmd-K palette', () => {
    it('opens a single setting on the tab it is on', () => {
        renderPalette();

        search('hardware');
        fireEvent.click(screen.getByRole('button', { name: /Hardware acceleration/ }));

        expect(screen.getByTestId('where')).toHaveTextContent('/admin/settings/playback');
    });

    it('opens it under the server on the multi-server form', () => {
        renderPalette('/admin/server/s1');

        search('hardware');
        fireEvent.click(screen.getByRole('button', { name: /Hardware acceleration/ }));

        expect(screen.getByTestId('where')).toHaveTextContent('/admin/server/s1/settings/playback');
    });

    it('says so when nothing matches', () => {
        renderPalette();

        search('zzzz');

        expect(screen.getByText('Nothing matches.')).toBeInTheDocument();
    });

    it.each([
        ['continue watching'],
        ['wide'],
        ['tiles'],
        ['trailers'],
        ['skip forward'],
        ['volume'],
        ['sounds'],
        ['bitrate'],
    ])('finds New Profile Defaults for "%s"', text => {
        renderPalette();

        search(text);

        expect(screen.getByRole('button', { name: /New Profile Defaults/ })).toBeInTheDocument();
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
        const field = screen.getByPlaceholderText('Find a page or a setting…');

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
        const field = screen.getByPlaceholderText('Find a page or a setting…');
        expect(field).toHaveFocus();

        await userEvent.type(field, 'logs');
        expect(field).toHaveValue('logs');
        expect(name).toHaveValue('');

        await userEvent.keyboard('{Escape}');
        expect(screen.queryByPlaceholderText('Find a page or a setting…')).not.toBeInTheDocument();
        expect(closeModal).not.toHaveBeenCalled();
        expect(name).toHaveFocus();

        await userEvent.keyboard('{Escape}');
        expect(closeModal).toHaveBeenCalledOnce();
    });
});
