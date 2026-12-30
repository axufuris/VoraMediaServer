import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { clientTemplateService, type AdminTemplateVM } from '../../../api/System/clientTemplateService';
import { userService, type UserVM } from '../../../api/Users/userService';
import TemplateSharingDialog from './TemplateSharingDialog';

const item = {
    template: { id: 'beach', name: 'Beach' },
    sharing: { everyone: true, accountIds: [], profileIds: [] },
} as unknown as AdminTemplateVM;
const users = [{ id: 'a1', displayName: 'Rivera', profiles: [{ id: 'p1', name: 'Kai' }, { id: 'p2', name: 'Noa' }] }] as unknown as UserVM[];

describe('TemplateSharingDialog', () => {
    it('shares with one profile, or with every profile on an account', async () => {
        vi.spyOn(userService, 'getAllUsers').mockResolvedValue(users);
        const setSharing = vi.spyOn(clientTemplateService, 'setSharing').mockResolvedValue(item);
        const onSaved = vi.fn();
        render(<TemplateSharingDialog item={item} isDefault={false} onClose={vi.fn()} onSaved={onSaved} />);

        fireEvent.click(screen.getByLabelText('Only the people picked here'));
        fireEvent.click(await screen.findByLabelText('Kai'));
        fireEvent.click(screen.getByRole('button', { name: 'Save' }));
        await waitFor(() => expect(onSaved).toHaveBeenCalled());
        expect(setSharing).toHaveBeenLastCalledWith('beach', { everyone: false, accountIds: [], profileIds: ['p1'] }, undefined);
    });

    it('shows every profile as picked while its account is', async () => {
        vi.spyOn(userService, 'getAllUsers').mockResolvedValue(users);
        render(<TemplateSharingDialog item={{ ...item, sharing: { everyone: false, accountIds: ['a1'], profileIds: [] } }} isDefault={false} onClose={vi.fn()} onSaved={vi.fn()} />);
        expect(await screen.findByLabelText('Noa')).toHaveProperty('checked', true);
        expect(screen.getByLabelText('Noa')).toHaveProperty('disabled', true);
    });

    it('keeps the server default shared with everyone', () => {
        vi.spyOn(userService, 'getAllUsers').mockResolvedValue(users);
        render(<TemplateSharingDialog item={item} isDefault onClose={vi.fn()} onSaved={vi.fn()} />);
        expect(screen.getByLabelText('Only the people picked here')).toHaveProperty('disabled', true);
    });
});
