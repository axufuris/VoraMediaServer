import { render, screen, fireEvent } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import DvrSessionCard from './DvrSessionCard';
import type { IptvRecordingSessionVM } from '../../api/Iptv/dvrService';

const session = (status: string): IptvRecordingSessionVM => ({
    id: 'session-1',
    title: 'Evening News',
    startTime: '2026-12-19T15:00:00Z',
    endTime: '2026-12-19T16:00:00Z',
    status,
    schedule: { channel: { name: 'News' } },
});

const renderCard = (status: string) => {
    const onDelete = vi.fn<(s: IptvRecordingSessionVM) => void>();
    const onStop = vi.fn<(s: IptvRecordingSessionVM) => void>();
    render(
        <DvrSessionCard
            session={session(status)}
            activeTab="Upcoming"
            playingId={null}
            formatTime={() => '3:00 PM'}
            getDurationString={() => '60 min'}
            onPlay={async () => {}}
            onDelete={onDelete}
            onStop={onStop}
        />,
    );
    return { onDelete, onStop };
};

describe('DvrSessionCard', () => {
    it('offers to stop a recording in progress', () => {
        const { onStop, onDelete } = renderCard('Recording');

        fireEvent.click(screen.getByRole('button', { name: /stop recording/i }));

        expect(onStop).toHaveBeenCalledWith(expect.objectContaining({ id: 'session-1' }));
        expect(onDelete).not.toHaveBeenCalled();
        expect(screen.queryByRole('button', { name: /cancel recording/i })).not.toBeInTheDocument();
    });

    it('offers to cancel a recording that has not started', () => {
        const { onStop, onDelete } = renderCard('Pending');

        fireEvent.click(screen.getByRole('button', { name: /cancel recording/i }));

        expect(onDelete).toHaveBeenCalled();
        expect(onStop).not.toHaveBeenCalled();
        expect(screen.queryByRole('button', { name: /stop recording/i })).not.toBeInTheDocument();
    });
});
