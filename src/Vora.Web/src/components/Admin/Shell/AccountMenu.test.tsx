import { afterEach, describe, expect, it, vi } from 'vitest';
import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import AccountMenu from './AccountMenu';
import { onProfileLeft } from '../../../utils/profileSessionEvents';

vi.mock('../../../hooks/useSignalREvent', () => ({ disconnectSignalR: () => { } }));

let stop = () => { };
afterEach(() => {
    stop();
    vi.restoreAllMocks();
});

describe('AccountMenu', () => {
    it('tells the player the profile is left when signing out', () => {
        const left = vi.fn();
        stop = onProfileLeft(left);
        const reload = vi.fn();
        vi.spyOn(window, 'location', 'get').mockReturnValue({ ...window.location, reload });
        render(<MemoryRouter><AccountMenu /></MemoryRouter>);

        fireEvent.click(screen.getByTitle('Account'));
        fireEvent.click(screen.getByRole('button', { name: 'Sign out' }));

        expect(left).toHaveBeenCalledTimes(1);
        expect(reload).toHaveBeenCalledTimes(1);
    });
});
