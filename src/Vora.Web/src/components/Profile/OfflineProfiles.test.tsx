import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { chooseOfflineProfile, offlineProfileId } from '../../offline/offlineMode';
import { bookInfo, fakeDownloads, PROFILE, savedDownload, type FakeDownloads } from '../../test/fakeDownloads';
import OfflineProfiles from './OfflineProfiles';

const show = (hasPin: boolean | null): FakeDownloads => {
    const fake = fakeDownloads(true);
    if (hasPin !== null) {
        fake.put(savedDownload(bookInfo()));
        fake.texts.set(`${PROFILE}//profile.json`, JSON.stringify({ id: PROFILE, accountId: 'a', name: 'Robin', imageUrl: null, hasPin, hours: { timeZone: 'UTC', blocks: [] } }));
    }
    render(
        <MemoryRouter initialEntries={['/profiles']}>
            <Routes>
                <Route path="/profiles" element={<OfflineProfiles />} />
                <Route path="/downloads" element={<p>The downloads</p>} />
            </Routes>
        </MemoryRouter>,
    );
    return fake;
};

const enterPin = async () => {
    fireEvent.click(await screen.findByText('Robin'));
    fireEvent.change(screen.getByPlaceholderText('••••'), { target: { value: '1234' } });
    fireEvent.click(screen.getByRole('button', { name: 'Enter' }));
};

describe('choosing a profile without the server', () => {
    afterEach(() => {
        chooseOfflineProfile(null);
        delete window.voraDesktop;
    });

    it('opens a profile without a PIN on its downloads', async () => {
        show(false);
        fireEvent.click(await screen.findByText('Robin'));

        expect(await screen.findByText('The downloads')).toBeTruthy();
        expect(offlineProfileId()).toBe(PROFILE);
    });

    it('asks for the PIN, and says how long to wait after too many wrong ones', async () => {
        const fake = show(true);
        vi.mocked(fake.bridge.checkPin).mockResolvedValue({ kind: 'wrong', waitSeconds: 300 });
        await enterPin();

        expect((await screen.findByRole('alert')).textContent).toBe('Too many wrong tries. Try again in 5 minutes.');
        expect(offlineProfileId()).toBeNull();
    });

    it('says what to do when the PIN was never entered with the server', async () => {
        const fake = show(true);
        vi.mocked(fake.bridge.checkPin).mockResolvedValue({ kind: 'unknown' });
        await enterPin();

        expect((await screen.findByRole('alert')).textContent).toContain('Connect to your server once');
    });

    it('offers to go online once the server answers, and never goes by itself', async () => {
        const fake = show(null);
        vi.mocked(fake.bridge.serverAnswers).mockResolvedValue(true);
        expect(await screen.findByText(/nothing is downloaded on this device/)).toBeTruthy();

        fireEvent.click(screen.getByRole('button', { name: 'Try again' }));
        const online = await screen.findByRole('button', { name: 'Go online' });
        expect(fake.bridge.goOnline).not.toHaveBeenCalled();
        fireEvent.click(online);
        expect(fake.bridge.goOnline).toHaveBeenCalledTimes(1);
    });
});
