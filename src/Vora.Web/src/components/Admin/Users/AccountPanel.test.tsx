import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, render, screen } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { UserVM } from '../../../api/Users/userService';
import type { UserProfileVM } from '../../../api/Users/profileService';
import { DialogProvider } from '../../../dialogs';
import AccountPanel from './AccountPanel';
import ShowtimesLocationModal from './ShowtimesLocationModal';

const user: UserVM = {
    id: 'u1',
    email: 'sam@example.com',
    displayName: 'Sam',
    isAdmin: false,
    hasAllLibraryAccess: true,
    allowedLibraryIds: [],
    canRequestMedia: false,
    requestApproval: 'ServerDefault',
    enableAiRecommendations: false,
    emailNotifyOnRequestAvailable: false,
    hasAllIptvAccess: false,
    allowedIptvPlaylistIds: [],
    canRecordLiveTv: false,
    dvrStorageQuotaBytes: 0,
    canTimeshiftIptv: false,
    canAddCustomPodcastFeeds: false,
    canUseDiscover: true,
    canUseReleaseCalendar: true,
    canSearchSubtitles: true,
    canUseReadAlong: true,
    canDownloadBookFiles: false,
    canSaveOffline: false,
    bestOfflineQuality: 'Original',
    hasPassword: true,
    signInProviders: [],
    profiles: [],
};

const renderPanel = (onClose: () => void, escapeCloses = true) => render(
    <MemoryRouter>
        <AccountPanel
            user={user} libraries={[]} iptvPlaylists={[]} templates={[]} isSelf={false} busy={false}
            escapeCloses={escapeCloses} onClose={onClose}
            onEditAccess={vi.fn()} onApplyTemplate={vi.fn(() => Promise.resolve())} onShowtimes={vi.fn()} onClearHistory={vi.fn()}
            onTurnOff={vi.fn(() => Promise.resolve())} onTurnOn={vi.fn(() => Promise.resolve())} onDelete={vi.fn(() => Promise.resolve())}
        />
    </MemoryRouter>
);

const pressEscape = (repeat = false) => {
    const event = new KeyboardEvent('keydown', { key: 'Escape', repeat, bubbles: true, cancelable: true });
    act(() => { document.body.dispatchEvent(event); });
    return event;
};

afterEach(() => cleanup());

describe('AccountPanel', () => {
    it('closes on Escape and claims the key', () => {
        const onClose = vi.fn();
        renderPanel(onClose);

        const event = pressEscape();

        expect(onClose).toHaveBeenCalledOnce();
        expect(event.defaultPrevented).toBe(true);
    });

    it('claims a held Escape without closing, so holding Esc closes one layer', () => {
        const onClose = vi.fn();
        renderPanel(onClose);

        expect(pressEscape(true).defaultPrevented).toBe(true);
        expect(onClose).not.toHaveBeenCalled();
    });

    it('leaves an Escape something inside it already answered', () => {
        const onClose = vi.fn();
        renderPanel(onClose);
        const claim = (e: KeyboardEvent) => { if (e.key === 'Escape') e.preventDefault(); };
        document.addEventListener('keydown', claim);

        pressEscape();
        document.removeEventListener('keydown', claim);

        expect(onClose).not.toHaveBeenCalled();
    });

    it('sits in the modal stack, so the showtimes modal opened over it closes first and the panel on the next Escape', () => {
        const closePanel = vi.fn();
        const closeShowtimes = vi.fn();
        const profile: UserProfileVM = {
            id: 'p1', name: 'Sam', isAdmin: false, hasPin: false,
            allowedMovieRatings: [], allowedTvRatings: [], allowedMusicRatings: [], blockUnratedContent: false,
            hasAllLibraryAccess: true, allowedLibraryIds: [], hasAllIptvAccess: false, allowedIptvPlaylistIds: [],
            accessSchedules: [], canRecordLiveTv: false, canAddCustomPodcastFeeds: false,
        };
        const withShowtimes = (shown: boolean) => (
            <DialogProvider>
                <MemoryRouter>
                    <AccountPanel
                        user={user} libraries={[]} iptvPlaylists={[]} templates={[]} isSelf={false} busy={false}
                        escapeCloses onClose={closePanel}
                        onEditAccess={vi.fn()} onApplyTemplate={vi.fn(() => Promise.resolve())} onShowtimes={vi.fn()} onClearHistory={vi.fn()}
                        onTurnOff={vi.fn(() => Promise.resolve())} onTurnOn={vi.fn(() => Promise.resolve())} onDelete={vi.fn(() => Promise.resolve())}
                    />
                    {shown && <ShowtimesLocationModal profile={profile} onClose={closeShowtimes} onSaved={vi.fn()} />}
                </MemoryRouter>
            </DialogProvider>
        );
        const { rerender } = render(withShowtimes(true));
        expect(screen.getByRole('dialog', { name: 'Movie showtimes location' })).toHaveAttribute('aria-modal', 'true');

        expect(pressEscape().defaultPrevented).toBe(true);
        expect(closeShowtimes).toHaveBeenCalledOnce();
        expect(closePanel).not.toHaveBeenCalled();

        rerender(withShowtimes(false));
        pressEscape();
        expect(closePanel).toHaveBeenCalledOnce();
    });

    it('leaves Escape alone while a dialog of its own is open', () => {
        const onClose = vi.fn();
        renderPanel(onClose, false);

        expect(pressEscape().defaultPrevented).toBe(false);
        expect(onClose).not.toHaveBeenCalled();
    });
});
