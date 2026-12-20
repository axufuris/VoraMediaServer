import { describe, it, expect, vi, beforeEach, afterEach } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import ProgramReminderNotices from './ProgramReminderNotices';
import type { ProgramReminderVM } from '../../api/Iptv/programReminderService';

const mocks = vi.hoisted(() => ({
    playMedia: vi.fn(),
    handlers: new Map<string, (payload: ProgramReminderVM) => void>(),
}));

vi.mock('../../contexts/usePlayer', () => ({ usePlayer: () => ({ playMedia: mocks.playMedia }) }));
vi.mock('../../hooks/useSignalREvent', () => ({
    useSignalREvent: (name: string, callback: (payload: ProgramReminderVM) => void) => { mocks.handlers.set(name, callback); },
}));

const NOW = new Date('2026-12-20T01:58:00Z').getTime();

const reminder = (id: string, title: string, startMs: number): ProgramReminderVM => ({
    id,
    channel: { id: `ch-${id}`, playlistId: 'p1', externalChannelId: 'fox', channelNumber: '2.1', name: 'FOX', streamUrl: `vora-channel:ch-${id}`, kind: 'Tv', isHiddenByAdmin: false } as ProgramReminderVM['channel'],
    programId: `prog-${id}`,
    title,
    startTime: new Date(startMs).toISOString(),
    endTime: new Date(startMs + 1_800_000).toISOString(),
});

const arrive = (r: ProgramReminderVM) => act(() => { mocks.handlers.get('ProgramReminderDue')?.(r); });

describe('ProgramReminderNotices', () => {
    beforeEach(() => {
        vi.useFakeTimers();
        vi.setSystemTime(NOW);
        mocks.playMedia.mockReset();
        mocks.handlers.clear();
    });

    afterEach(() => {
        vi.useRealTimers();
    });

    it('shows nothing until a reminder arrives, then the programme with Watch and Dismiss', () => {
        render(<ProgramReminderNotices />);
        expect(screen.queryByRole('status')).toBeNull();

        arrive(reminder('a', 'The Simpsons', NOW + 120_000));

        expect(screen.getByText('Starting soon')).toBeInTheDocument();
        expect(screen.getByText('The Simpsons')).toBeInTheDocument();
        expect(screen.getByText(/on 2\.1 FOX$/)).toBeInTheDocument();

        fireEvent.click(screen.getByRole('button', { name: 'Dismiss' }));
        expect(screen.queryByText('The Simpsons')).toBeNull();
    });

    it('Watch plays the channel and puts the notice away', () => {
        render(<ProgramReminderNotices />);
        arrive(reminder('a', 'The Simpsons', NOW + 120_000));

        fireEvent.click(screen.getByRole('button', { name: 'Watch' }));

        expect(mocks.playMedia).toHaveBeenCalledWith(expect.objectContaining({ id: 'ch-a', streamUrl: 'vora-channel:ch-a', subtitle: 'The Simpsons', playbackContextType: 'LiveTv' }));
        expect(screen.queryByText('The Simpsons')).toBeNull();
    });

    it('keeps the three newest and drops one once its programme has ended', () => {
        render(<ProgramReminderNotices />);
        arrive(reminder('a', 'First', NOW - 1_700_000));
        arrive(reminder('b', 'Second', NOW + 60_000));
        arrive(reminder('c', 'Third', NOW + 60_000));
        arrive(reminder('d', 'Fourth', NOW + 60_000));

        expect(screen.queryByText('First')).toBeNull();
        expect(screen.getAllByRole('button', { name: 'Watch' })).toHaveLength(3);

        act(() => { vi.advanceTimersByTime(31 * 60_000); });
        expect(screen.queryByRole('status')).toBeNull();
    });
});
