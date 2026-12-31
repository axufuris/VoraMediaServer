import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { DialogProvider } from '../../dialogs';
import { themeService, type AdminThemeVM } from '../../api/System/themeService';
import AdminThemeEditorPage from './ThemeEditorPage';

const harbor = (revision: string): AdminThemeVM => ({
    theme: { id: 'harbor', name: 'Harbor', version: '1.0.0', isBuiltIn: false, revision },
    canEdit: true,
    warnings: [],
    manifest: { id: 'harbor', name: 'Harbor', version: '1.0.0', tokens: { colors: {} } },
});

function open() {
    render(
        <DialogProvider>
            <MemoryRouter initialEntries={['/admin/appearance/harbor']}>
                <Routes>
                    <Route path="/admin/appearance/:themeId" element={<AdminThemeEditorPage />} />
                    <Route path="/admin/appearance" element={<p>The list</p>} />
                </Routes>
            </MemoryRouter>
        </DialogProvider>,
    );
}

const isOpen = (tab: string) => screen.getByRole('tab', { name: tab }).getAttribute('aria-selected') === 'true';

describe('AdminThemeEditorPage', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
        vi.spyOn(themeService, 'get').mockResolvedValue(harbor('1'));
        vi.spyOn(themeService, 'check').mockResolvedValue({ problem: null, warnings: [] });
    });

    it('has settings for the menu, the fields and the size, and none for posters or holidays', async () => {
        const update = vi.spyOn(themeService, 'update').mockResolvedValue(harbor('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Menu and top bar' }));
        fireEvent.change(screen.getByLabelText('Width'), { target: { value: '280' } });
        fireEvent.click(screen.getByRole('tab', { name: 'Size and cards' }));
        fireEvent.change(screen.getByLabelText('Size of everything'), { target: { value: '0' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(update).toHaveBeenCalledWith(
            'harbor',
            { ...harbor('1').manifest, tokens: { colors: {}, layout: { sidebarWidth: '280px' } }, style: { page: { size: 'compact' } } },
            '1',
            undefined,
        ));
        expect(screen.queryByRole('tab', { name: 'Posters' })).toBeNull();
        expect(screen.queryByRole('tab', { name: 'Holiday extras' })).toBeNull();
        await waitFor(() => expect(screen.getByRole('button', { name: 'Save' })).toHaveProperty('disabled', true));
    });

    it('opens the preview page that shows the setting', async () => {
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Glass' }));
        expect(isOpen('Dashboard')).toBe(true);
        fireEvent.change(screen.getByLabelText('Menus, dialogs and buttons'), { target: { value: '1' } });
        expect(isOpen('Menus and messages')).toBe(true);
    });

    it('starts underlined tabs from the built-in theme it is made from', async () => {
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Buttons, tabs and fields' }));
        const style = screen.getByLabelText<HTMLSelectElement>('Style');
        expect(style.selectedOptions[0].text).toBe('Underline');
    });

    it('takes a picture for page titles without a phone crop', async () => {
        vi.spyOn(themeService, 'addPicture').mockResolvedValue('pic-1.webp');
        const update = vi.spyOn(themeService, 'update').mockResolvedValue(harbor('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Pictures' }));
        fireEvent.change(screen.getByLabelText('Picture for Page titles'), { target: { files: [new File(['x'], 'a.png', { type: 'image/png' })] } });
        await screen.findByRole('button', { name: 'Remove' });
        expect(screen.queryByTestId('crop-Phone')).toBeNull();
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(update.mock.calls[0]?.[1].backgrounds?.pageHeader?.image).toBe('pic-1.webp'));
    });

    it('asks before leaving with changes', async () => {
        open();
        fireEvent.change(await screen.findByLabelText('Name'), { target: { value: 'Shore' } });
        fireEvent.click(screen.getByRole('button', { name: 'Back' }));
        fireEvent.click(await screen.findByRole('button', { name: 'Leave' }));
        expect(await screen.findByText('The list')).toBeTruthy();
    });

    it('does not open a built-in theme', async () => {
        vi.spyOn(themeService, 'get').mockResolvedValue({ ...harbor('1'), canEdit: false });
        open();
        expect(await screen.findByText('Copy it and change the copy.')).toBeTruthy();
    });
});
