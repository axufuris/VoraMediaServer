import { describe, expect, it, vi } from 'vitest';
import { render, screen } from '@testing-library/react';
import GuideRow, { type CleanedProgram } from './GuideRow';
import type { IptvChannelVM } from '../../../../api/Iptv/iptvAdminService';

const start = new Date('2026-12-31T20:00:00Z');
const at = (minutes: number) => start.getTime() + minutes * 60000;

const program = (id: string, from: number, to: number): CleanedProgram => ({
    id, channelId: 'ch', title: id, contentRating: '',
    startTime: new Date(at(from)).toISOString(), endTime: new Date(at(to)).toISOString(),
    _safeStart: at(from), _safeEnd: at(to),
});

const props = {
    channel: { id: 'c1', externalChannelId: 'ch', name: 'News', streamUrl: '' } as IptvChannelVM,
    cleanPrograms: [program('Early', 0, 30), program('Late', 30, 60)],
    timelineStart: start,
    timelineEnd: new Date(at(120)),
    recordingSessions: [],
    isCurrentlyPlaying: false,
    isFavorite: false,
    onPlay: vi.fn(),
    onHover: vi.fn(),
    onRightClick: vi.fn(),
    onProgramContextMenu: vi.fn(),
};

const tileOf = (title: string) => screen.getByText(title).closest<HTMLElement>('.vora-guide-tile')!;

describe('GuideRow', () => {
    it('moves the airing look to the next programme as the clock passes it', () => {
        const { rerender } = render(<GuideRow {...props} nowMs={at(10)} />);
        expect(tileOf('Early').style.zIndex).toBe('10');
        expect(tileOf('Late').style.zIndex).toBe('0');

        rerender(<GuideRow {...props} nowMs={at(30)} />);
        expect(tileOf('Early').style.zIndex).toBe('0');
        expect(tileOf('Late').style.zIndex).toBe('10');
    });
});
