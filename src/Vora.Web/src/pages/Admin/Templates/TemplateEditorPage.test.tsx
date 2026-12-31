import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { DialogProvider } from '../../../dialogs';
import { clientTemplateService, type AdminTemplateVM } from '../../../api/System/clientTemplateService';
import AdminTemplateEditorPage from './TemplateEditorPage';

const beach = (revision: string): AdminTemplateVM => ({
    template: { id: 'beach', name: 'Beach', version: '1.0.0', isBuiltIn: false, revision },
    canEdit: true,
    sharing: { everyone: false, accountIds: [], profileIds: [] },
    warnings: [],
    manifest: { id: 'beach', name: 'Beach', version: '1.0.0', extends: 'vora-noir', tokens: { colors: {} } },
});

function open() {
    render(
        <DialogProvider>
            <MemoryRouter initialEntries={['/admin/client-templates/beach']}>
                <Routes>
                    <Route path="/admin/client-templates/:templateId" element={<AdminTemplateEditorPage />} />
                    <Route path="/admin/client-templates" element={<p>The list</p>} />
                </Routes>
            </MemoryRouter>
        </DialogProvider>,
    );
}

describe('AdminTemplateEditorPage', () => {
    beforeEach(() => {
        vi.restoreAllMocks();
        vi.stubGlobal('ResizeObserver', class { observe() {} disconnect() {} });
        vi.spyOn(clientTemplateService, 'getAdminTemplate').mockResolvedValue(beach('1'));
        vi.spyOn(clientTemplateService, 'check').mockResolvedValue({ problem: null, warnings: ['Hard to read'] });
    });

    it('saves only what was changed, with the revision it was opened at', async () => {
        const update = vi.spyOn(clientTemplateService, 'update').mockResolvedValue(beach('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Buttons and tabs' }));
        expect(screen.getByRole('button', { name: 'Save' })).toHaveProperty('disabled', true);

        fireEvent.change(screen.getByLabelText('Shape'), { target: { value: '2' } });
        expect(screen.queryAllByLabelText('Corner size')).toHaveLength(1);
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(update).toHaveBeenCalledWith('beach', { ...beach('1').manifest, style: { buttons: { shape: 'pill' } } }, '1', undefined));
    });

    it('has a tab of its own for the glass look, also for a template that never chose one', async () => {
        const update = vi.spyOn(clientTemplateService, 'update').mockResolvedValue(beach('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Glass' }));
        const look = screen.getByLabelText<HTMLSelectElement>('Menus, dialogs and buttons');
        expect([...look.options].map(option => option.text)).toEqual(expect.arrayContaining(['Frosted glass', 'Tinted glass']));

        fireEvent.change(look, { target: { value: [...look.options].find(option => option.text === 'Tinted glass')!.value } });
        expect(screen.getByRole('tab', { name: 'Menus and messages' }).getAttribute('aria-selected')).toBe('true');
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(update).toHaveBeenCalledWith('beach', { ...beach('1').manifest, style: { surfaces: { look: 'tinted' } } }, '1', undefined));
    });

    it('fills in the shades that go with a main color', async () => {
        const update = vi.spyOn(clientTemplateService, 'update').mockResolvedValue(beach('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Colors' }));
        fireEvent.change(screen.getByLabelText('Accent: pick a color'), { target: { value: '#ffe08a' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(update).toHaveBeenCalled());
        expect(update.mock.calls[0][1].tokens.colors).toMatchObject({ accent500: '#ffe08a', accentContrast: '#111111' });
    });

    it('offers only the sides that matter for a picture, and previews the page it is on', async () => {
        const item = beach('1');
        item.manifest!.backgrounds = { titlePage: { image: 'https://example.test/a.jpg' } };
        vi.spyOn(clientTemplateService, 'getAdminTemplate').mockResolvedValue(item);
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Pictures' }));

        const picture = document.querySelector<HTMLImageElement>('img[src="https://example.test/a.jpg"]')!;
        Object.defineProperties(picture, { naturalWidth: { value: 2560 }, naturalHeight: { value: 1440 } });
        fireEvent.load(picture);
        const keep = screen.getByLabelText<HTMLSelectElement>('Part to keep in view');
        expect([...keep.options].map(option => option.text)).toEqual(['Middle', 'Left', 'Right']);

        expect(screen.getByRole('tab', { name: 'Home' }).getAttribute('aria-selected')).toBe('true');
        fireEvent.change(keep, { target: { value: 'right' } });
        expect(screen.getByRole('tab', { name: 'A title' }).getAttribute('aria-selected')).toBe('true');
        expect(screen.getByTestId('crop-Phone').style.left).not.toBe('0%');
    });

    it('undoes a main color, with its shades, back to the saved ones', async () => {
        const item = beach('1');
        item.manifest!.tokens.colors = { accent500: '#112233', accentHover: '#223344' };
        vi.spyOn(clientTemplateService, 'getAdminTemplate').mockResolvedValue(item);
        const update = vi.spyOn(clientTemplateService, 'update').mockResolvedValue(beach('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Colors' }));
        expect(screen.queryByRole('button', { name: 'Undo Accent' })).toBeNull();
        fireEvent.change(screen.getByLabelText('Accent: pick a color'), { target: { value: '#ffe08a' } });
        fireEvent.click(screen.getByRole('button', { name: 'Undo Accent' }));
        expect(screen.queryByRole('button', { name: 'Undo Accent' })).toBeNull();
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(update).toHaveBeenCalled());
        expect(update.mock.calls[0][1].tokens.colors).toEqual({ accent500: '#112233', accentHover: '#223344' });
    });

    it('keeps the opacity when a new color is typed', async () => {
        const update = vi.spyOn(clientTemplateService, 'update').mockResolvedValue(beach('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Colors' }));
        fireEvent.change(screen.getByLabelText('Behind a dialog: opacity, in percent'), { target: { value: '40' } });
        fireEvent.change(screen.getByLabelText('Behind a dialog'), { target: { value: '#102030' } });
        fireEvent.blur(screen.getByLabelText('Behind a dialog'));
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));

        await waitFor(() => expect(update).toHaveBeenCalled());
        expect(update.mock.calls[0][1].tokens.colors).toMatchObject({ bgOverlay: 'rgba(16, 32, 48, 0.4)' });
    });

    it('opens and folds the menu in the preview, starting from what the device does', async () => {
        open();
        const state = () => screen.getByRole('tab', { name: 'Menu open' }).getAttribute('aria-selected');
        await screen.findByRole('tab', { name: 'Menu open' });
        expect(state()).toBe('true');
        fireEvent.click(screen.getByRole('tab', { name: 'Menu folded' }));
        expect(state()).toBe('false');
        fireEvent.click(screen.getByRole('tab', { name: 'TV' }));
        expect(state()).toBe('false');
        fireEvent.click(screen.getByRole('tab', { name: 'Menu open' }));
        expect(state()).toBe('true');
        fireEvent.click(screen.getByRole('tab', { name: 'Phone' }));
        expect(screen.getByRole('tab', { name: 'Menu hidden' }).getAttribute('aria-selected')).toBe('true');
    });

    it('lets the menu do one thing when it is not in use, or nothing', async () => {
        const update = vi.spyOn(clientTemplateService, 'update').mockResolvedValue(beach('2'));
        open();
        fireEvent.click(await screen.findByRole('tab', { name: 'Menu' }));
        const pick = (label: string) => {
            const rest = screen.getByLabelText<HTMLSelectElement>('When not in use');
            fireEvent.change(rest, { target: { value: [...rest.options].find(option => option.text === label)!.value } });
        };
        pick('Hidden');
        fireEvent.click(screen.getByRole('button', { name: 'Reset When not in use' }));
        expect(screen.getByLabelText<HTMLSelectElement>('When not in use').value).toBe('');

        pick('Hidden');
        pick('Shrinks to icons');
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(update).toHaveBeenCalledWith('beach', { ...beach('1').manifest, style: { navigation: { autoCollapse: true } } }, '1', undefined));
    });

    it('shows what the server warns about', async () => {
        open();
        expect(await screen.findByText('Hard to read')).toBeTruthy();
    });

    it('asks before leaving with changes, and before loading a newer save over them', async () => {
        vi.spyOn(clientTemplateService, 'update').mockRejectedValue({ response: { status: 409, data: { message: 'changed' } } });
        open();
        fireEvent.change(await screen.findByLabelText('Name'), { target: { value: 'Shore' } });
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));
        fireEvent.click(await screen.findByRole('button', { name: 'Keep mine open' }));
        await waitFor(() => expect(screen.queryByRole('button', { name: 'Keep mine open' })).toBeNull());
        expect(screen.getByLabelText('Name')).toHaveProperty('value', 'Shore');

        fireEvent.click(screen.getByRole('button', { name: 'Back' }));
        fireEvent.click(await screen.findByRole('button', { name: 'Leave' }));
        expect(await screen.findByText('The list')).toBeTruthy();
    });
});
