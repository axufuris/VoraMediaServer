import { act, fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, useNavigate } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { themeService } from '../api/System/themeService';
import { StorageKeys } from '../utils/storageKeys';
import { ThemeProvider } from './ThemeProvider';
import type { PartialThemeManifest } from './types';
import { useTheme } from './useTheme';

const events = new Map<string, () => void>();
vi.mock('../hooks/useSignalREvent', () => ({ useSignalREvent: (name: string, handler: () => void) => { events.set(name, handler); } }));

const harbor = (accent: string): PartialThemeManifest => ({
    id: 'harbor', name: 'Harbor', version: '1.0.0', tokens: { colors: { accent500: accent } }, backgrounds: { canvas: { image: 'sea.webp' } },
});
const accent = () => document.documentElement.style.getPropertyValue('--vora-accent-500');

function Active() {
    return <p>{useTheme().active.id}</p>;
}

const open = () => render(<MemoryRouter initialEntries={['/admin']}><ThemeProvider><Active /></ThemeProvider></MemoryRouter>);

function ToAdmin() {
    const navigate = useNavigate();
    return <button onClick={() => navigate('/admin')}>Admin</button>;
}

describe('ThemeProvider', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        localStorage.clear();
        localStorage.setItem(StorageKeys.profileToken, 'token');
    });

    it('fills in a custom theme from Vora Dark and finds its pictures on the server', async () => {
        vi.spyOn(themeService, 'getActive').mockResolvedValue({ themeId: 'harbor', revision: '1' });
        vi.spyOn(themeService, 'getManifest').mockResolvedValue(harbor('#112233'));
        open();

        await screen.findByText('harbor');
        await waitFor(() => expect(accent()).toBe('#112233'));
        const root = document.documentElement;
        expect(root.style.getPropertyValue('--vora-bg-canvas')).not.toBe('');
        expect(root.getAttribute('data-vora-tabs')).toBe('underline');
        expect(root.style.getPropertyValue('--vora-bg-canvas-image')).toContain('/admin/themes/harbor/assets/sea.webp');
    });

    it('shows the theme again when the one in use was edited', async () => {
        const getActive = vi.spyOn(themeService, 'getActive').mockResolvedValue({ themeId: 'harbor', revision: '1' });
        const getManifest = vi.spyOn(themeService, 'getManifest').mockResolvedValue(harbor('#112233'));
        open();
        await waitFor(() => expect(accent()).toBe('#112233'));

        getActive.mockResolvedValue({ themeId: 'harbor', revision: '2' });
        getManifest.mockResolvedValue(harbor('#445566'));
        act(() => { events.get('AdminThemeChanged')?.(); });
        await waitFor(() => expect(accent()).toBe('#445566'));
    });

    it('asks for the theme when someone signs in and opens the admin without a reload', async () => {
        localStorage.clear();
        vi.spyOn(themeService, 'getActive').mockResolvedValue({ themeId: 'vora-ocean' });
        render(<MemoryRouter initialEntries={['/login']}><ThemeProvider><Active /><ToAdmin /></ThemeProvider></MemoryRouter>);
        expect(screen.getByText('vora-dark')).toBeTruthy();

        localStorage.setItem(StorageKeys.profileToken, 'token');
        fireEvent.click(screen.getByText('Admin'));
        expect(await screen.findByText('vora-ocean')).toBeTruthy();
    });

    it('starts from the copy it saved, and downloads nothing while the revision is the same', async () => {
        vi.spyOn(themeService, 'getActive').mockResolvedValue({ themeId: 'harbor', revision: '1' });
        const getManifest = vi.spyOn(themeService, 'getManifest').mockResolvedValue(harbor('#112233'));
        const first = open();
        await screen.findByText('harbor');
        first.unmount();

        open();
        expect(screen.getByText('harbor')).toBeTruthy();
        await waitFor(() => expect(themeService.getActive).toHaveBeenCalledTimes(2));
        expect(getManifest).toHaveBeenCalledTimes(1);
    });
});
