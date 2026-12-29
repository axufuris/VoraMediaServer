import { afterEach, describe, expect, it, vi } from 'vitest';
import { act, cleanup, render } from '@testing-library/react';
import { MemoryRouter } from 'react-router-dom';
import type { UserVM } from '../../../api/Users/userService';
import AccountPanel from './AccountPanel';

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

    it('leaves Escape alone while a dialog of its own is open', () => {
        const onClose = vi.fn();
        renderPanel(onClose, false);

        expect(pressEscape().defaultPrevented).toBe(false);
        expect(onClose).not.toHaveBeenCalled();
    });
});
