import { beforeEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { Link, MemoryRouter } from 'react-router-dom';
import { ClientTemplateProvider } from './ClientTemplateProvider';
import { useClientTemplate } from './useClientTemplate';
import { clientTemplateService } from '../api/System/clientTemplateService';
import { StorageKeys } from '../utils/storageKeys';

vi.mock('../hooks/useSignalREvent', () => ({ useSignalREvent: vi.fn() }));

const tokenFor = (profileId: string) => `x.${btoa(JSON.stringify({ sub: profileId }))}.x`;

function Page() {
    return <><p>{useClientTemplate().active.id}</p><Link to="/">Home</Link><Link to="/music">Music</Link><Link to="/podcasts">Podcasts</Link></>;
}

const open = (page: string) => fireEvent.click(screen.getByText(page));

describe('ClientTemplateProvider', () => {
    beforeEach(() => localStorage.clear());

    it("shows a profile's template as soon as it signs in, and again for the next profile", async () => {
        const getActive = vi.spyOn(clientTemplateService, 'getActive').mockResolvedValue({ templateId: 'vora-aurora', source: 'Profile' });
        render(<MemoryRouter initialEntries={['/login']}><ClientTemplateProvider><Page /></ClientTemplateProvider></MemoryRouter>);
        expect(screen.getByText('vora-cinema')).toBeTruthy();
        expect(getActive).not.toHaveBeenCalled();

        localStorage.setItem(StorageKeys.profileToken, tokenFor('one'));
        open('Home');
        await screen.findByText('vora-aurora');

        getActive.mockResolvedValue({ templateId: 'vora-cinema', source: 'Default' });
        localStorage.setItem(StorageKeys.profileToken, tokenFor('two'));
        open('Music');
        await screen.findByText('vora-cinema');

        open('Podcasts');
        await waitFor(() => expect(getActive).toHaveBeenCalledTimes(2));
    });
});
