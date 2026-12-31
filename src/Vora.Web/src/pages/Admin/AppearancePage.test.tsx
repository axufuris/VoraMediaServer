import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { DialogProvider } from '../../dialogs';
import { themeService, type AdminThemeVM } from '../../api/System/themeService';
import { voraDark } from '../../theme/themes/voraDark';
import { ThemeContext } from '../../theme/useTheme';
import AppearancePage from './AppearancePage';

vi.mock('../../hooks/useSignalREvent', () => ({ useSignalREvent: () => {} }));

const dark: AdminThemeVM = { theme: { id: 'vora-dark', name: 'Vora Dark', version: '1.0.0', isBuiltIn: true }, canEdit: false, warnings: [], manifest: null };
const harbor: AdminThemeVM = {
    theme: { id: 'harbor', name: 'Harbor', version: '1.0.0', isBuiltIn: false, revision: '7' },
    canEdit: true,
    warnings: ['Hard to read'],
    manifest: { id: 'harbor', name: 'Harbor', version: '1.0.0', tokens: { colors: {} } },
};
const setActive = vi.fn<(id: string, revision?: string | null) => Promise<boolean>>();

function open() {
    render(
        <ThemeContext value={{ active: voraDark, setActive }}>
            <DialogProvider>
                <MemoryRouter initialEntries={['/admin/appearance']}>
                    <Routes>
                        <Route path="/admin/appearance" element={<AppearancePage />} />
                        <Route path="/admin/appearance/:themeId" element={<p>The editor</p>} />
                    </Routes>
                </MemoryRouter>
            </DialogProvider>
        </ThemeContext>,
    );
}

describe('AppearancePage', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        setActive.mockReset().mockResolvedValue(true);
        vi.spyOn(themeService, 'getAll').mockResolvedValue([dark, harbor]);
        vi.spyOn(themeService, 'getActive').mockResolvedValue({ themeId: 'vora-dark' });
    });

    it('marks one default and moves it to the theme an admin picks', async () => {
        open();
        fireEvent.click(await screen.findByRole('button', { name: 'Set Harbor as default' }));

        expect(await screen.findByRole('button', { name: 'Set Vora Dark as default' })).toBeTruthy();
        expect(screen.queryByRole('button', { name: 'Set Harbor as default' })).toBeNull();
        expect(screen.getAllByText('Default')).toHaveLength(1);
        expect(setActive).toHaveBeenCalledWith('harbor', '7');
    });

    it('lets only a custom theme be edited, exported or deleted', async () => {
        open();
        await screen.findByRole('button', { name: 'Edit Harbor' });
        expect(screen.getByRole('button', { name: 'Export Harbor' })).toBeTruthy();
        expect(screen.getByText('Hard to read')).toBeTruthy();
        for (const action of ['Edit', 'Export', 'Delete']) expect(screen.queryByRole('button', { name: `${action} Vora Dark` })).toBeNull();
    });

    it('makes a copy of a built-in theme and opens it', async () => {
        const create = vi.spyOn(themeService, 'create').mockResolvedValue(harbor);
        open();
        fireEvent.click(await screen.findByRole('button', { name: 'Copy Vora Dark' }));
        fireEvent.click(await screen.findByRole('button', { name: 'Create' }));

        expect(await screen.findByText('The editor')).toBeTruthy();
        expect(create.mock.calls[0][0]).toMatchObject({ name: 'Vora Dark copy', extends: 'vora-dark' });
    });

    it('asks before deleting', async () => {
        const remove = vi.spyOn(themeService, 'remove').mockResolvedValue();
        open();
        fireEvent.click(await screen.findByRole('button', { name: 'Delete Harbor' }));
        expect(remove).not.toHaveBeenCalled();
        fireEvent.click(await screen.findByRole('button', { name: 'Delete' }));
        await waitFor(() => expect(remove).toHaveBeenCalledWith('harbor', undefined));
    });
});
