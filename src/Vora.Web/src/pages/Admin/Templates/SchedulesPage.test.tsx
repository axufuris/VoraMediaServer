import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import { expect, it, vi } from 'vitest';
import { DialogProvider } from '../../../dialogs';
import { clientTemplateService, type AdminTemplateVM } from '../../../api/System/clientTemplateService';
import AdminTemplateSchedulesPage from './SchedulesPage';

const beach: AdminTemplateVM = {
    template: { id: 'beach', name: 'Beach', version: '1.0.0', isBuiltIn: false },
    canEdit: true,
    sharing: { everyone: false, accountIds: ['a1'], profileIds: [] },
    warnings: [],
    manifest: { id: 'beach', name: 'Beach', version: '1.0.0', tokens: { colors: {} } },
};

it('shares a limited template with everyone before making it the default', async () => {
    vi.spyOn(clientTemplateService, 'getAdminTemplates').mockResolvedValue([beach]);
    vi.spyOn(clientTemplateService, 'getSchedules').mockResolvedValue([]);
    vi.spyOn(clientTemplateService, 'getDefault').mockResolvedValue('vora-cinema');
    const setSharing = vi.spyOn(clientTemplateService, 'setSharing').mockResolvedValue({ ...beach, sharing: { ...beach.sharing, everyone: true } });
    const setDefault = vi.spyOn(clientTemplateService, 'setDefault').mockResolvedValue();
    render(<DialogProvider><MemoryRouter><AdminTemplateSchedulesPage /></MemoryRouter></DialogProvider>);

    fireEvent.click(await screen.findByRole('button', { name: 'Set Beach as default' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel' }));
    expect(setDefault).not.toHaveBeenCalled();

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Cancel' })).toBeNull());
    fireEvent.click(screen.getByRole('button', { name: 'Set Beach as default' }));
    fireEvent.click(await screen.findByRole('button', { name: 'Share and set as default' }));
    await waitFor(() => expect(setDefault).toHaveBeenCalledWith('beach', undefined));
    expect(setSharing).toHaveBeenCalledWith('beach', { everyone: true, accountIds: ['a1'], profileIds: [] }, undefined);
    expect(await screen.findByText('Shared with everyone.')).toBeTruthy();
});
