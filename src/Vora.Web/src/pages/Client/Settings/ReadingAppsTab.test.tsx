import { fireEvent, render, screen, waitFor, within } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import ReadingAppsTab from './ReadingAppsTab';

const mocks = vi.hoisted(() => ({ get: vi.fn(), createKey: vi.fn(), removeKey: vi.fn(), confirm: vi.fn(), alert: vi.fn() }));
vi.mock('../../../api/ReaderApps/readerAppService', () => ({ readerAppService: { get: mocks.get, createKey: mocks.createKey, removeKey: mocks.removeKey } }));
vi.mock('../../../dialogs', () => ({ useDialog: () => ({ confirm: mocks.confirm, alert: mocks.alert }) }));

const kobo = { id: 'k1', name: 'Kobo', prefix: 'abcde', createdAt: '2027-01-01T00:00:00Z', lastUsedAt: null, lastUsedFrom: null };
const tab = () => render(<ReadingAppsTab serverId="home" serverUrl="https://vora.example/" profileName="Sam" />);

describe('ReadingAppsTab', () => {
    beforeEach(() => {
        vi.clearAllMocks();
        mocks.get.mockResolvedValue({ catalogPath: '/opds', syncPath: '/koreader', canDownload: true, keys: [kobo] });
    });

    it('shows the addresses to enter in the app', async () => {
        tab();

        expect(await screen.findByLabelText('Catalog address (OPDS)')).toHaveValue('https://vora.example/opds');
        expect(screen.getByLabelText('KOReader progress sync server')).toHaveValue('https://vora.example/koreader');
        expect(screen.getByLabelText('User name')).toHaveValue('Sam');
        expect(screen.queryByText(/can't download book files/)).not.toBeInTheDocument();
    });

    it('makes a key and shows it once', async () => {
        mocks.createKey.mockResolvedValue({ key: { ...kobo, id: 'k2', name: 'Tablet' }, secret: 'aaaaa-bbbbb-ccccc-ddddd' });
        tab();

        fireEvent.change(await screen.findByLabelText('App or device'), { target: { value: ' Tablet ' } });
        fireEvent.click(screen.getByRole('button', { name: 'Make a key' }));

        expect(await screen.findByLabelText('Password')).toHaveValue('aaaaa-bbbbb-ccccc-ddddd');
        expect(mocks.createKey).toHaveBeenCalledWith('Tablet', 'home');
        expect(within(screen.getByRole('list', { name: 'Keys' })).getByText('Tablet')).toBeInTheDocument();
    });

    it('removes a key only after asking', async () => {
        mocks.confirm.mockResolvedValueOnce(false).mockResolvedValueOnce(true);
        mocks.removeKey.mockResolvedValue(undefined);
        tab();

        fireEvent.click(await screen.findByRole('button', { name: 'Remove Kobo' }));
        await waitFor(() => expect(mocks.confirm).toHaveBeenCalledTimes(1));
        expect(mocks.removeKey).not.toHaveBeenCalled();

        fireEvent.click(screen.getByRole('button', { name: 'Remove Kobo' }));
        expect(await screen.findByText('No keys yet.')).toBeInTheDocument();
        expect(mocks.removeKey).toHaveBeenCalledWith('k1', 'home');
    });

    it('says what an account without downloads gets', async () => {
        mocks.get.mockResolvedValue({ catalogPath: '/opds', syncPath: '/koreader', canDownload: false, keys: [] });
        tab();

        expect(await screen.findByText(/lists only comics/)).toBeInTheDocument();
    });

    it('says so when the settings cannot be loaded', async () => {
        mocks.get.mockRejectedValue(new Error('offline'));
        tab();

        expect(await screen.findByRole('alert')).toHaveTextContent("couldn't be loaded");
    });
});
