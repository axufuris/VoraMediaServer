import { describe, expect, it, vi } from 'vitest';
import { readFileSync } from 'node:fs';
import { render } from '@testing-library/react';
import type { IptvChannelVM } from '../../../api/Iptv/iptvAdminService';
import type { IptvProgramDto } from '../../../api/Iptv/iptvClientService';
import LiveTvRecordModal from './LiveTvRecordModal';

const zIndexes = (classes: string): number[] => Array.from(classes.matchAll(/z-\[(\d+)\]/g), match => Number(match[1]));

describe('LiveTvRecordModal', () => {
    it('stacks over every layer of the Live TV player it renders in, and stays out of the band kept for full-size players and dialogs', () => {
        const { container } = render(
            <LiveTvRecordModal
                channel={{ id: 'c1', name: 'News' } as IptvChannelVM}
                program={{ id: 'p1', title: 'Evening News', startTime: '2026-12-29T18:00:00Z', endTime: '2026-12-29T19:00:00Z' } as IptvProgramDto}
                formatTime={() => '18:00'} recordRetention={0} onChangeRetention={vi.fn()}
                onRecordEpisode={vi.fn()} onRecordSeries={vi.fn()} onCancel={vi.fn()}
            />,
        );
        const [own] = zIndexes((container.firstChild as HTMLElement).className);
        const playerLayers = zIndexes(readFileSync('src/components/Player/LiveTvPlayer.tsx', 'utf8')).filter(z => z < 99999);

        expect(playerLayers.length).toBeGreaterThan(0);
        expect(own).toBeGreaterThan(Math.max(...playerLayers));
        expect(own).toBeLessThan(99999);
    });
});
