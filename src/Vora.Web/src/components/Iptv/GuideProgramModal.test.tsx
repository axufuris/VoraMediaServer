import { describe, expect, it, vi } from 'vitest';
import { act, fireEvent, render, screen } from '@testing-library/react';
import type { IptvChannelVM } from '../../api/Iptv/iptvAdminService';
import type { IptvProgramDto } from '../../api/Iptv/iptvClientService';
import GuideProgramModal from './GuideProgramModal';

const channel = { id: 'c1', name: 'News' } as IptvChannelVM;
const program = { id: 'p1', title: 'Late News', startTime: '2026-12-29T22:00:00Z', endTime: '2026-12-29T23:00:00Z' } as IptvProgramDto;

describe('GuideProgramModal', () => {
    it('says what the programme is about, which the guide itself only shows on hover', () => {
        render(
            <GuideProgramModal
                channel={channel} program={{ ...program, description: 'The day in review.' }} canRecord={false} formatTimeRange={() => '22:00 - 23:00'}
                onPlay={vi.fn()} onRecordEpisode={vi.fn()} onRecordSeries={vi.fn()} onCancel={vi.fn()}
            />
        );

        expect(screen.getByText('The day in review.')).toBeInTheDocument();
    });

    it('schedules once however often a record button is pressed while the request is out, and holds both until it answers', async () => {
        let answer: () => void = () => { };
        const onRecordEpisode = vi.fn(() => new Promise<void>(resolve => { answer = resolve; }));
        const onRecordSeries = vi.fn();
        render(
            <GuideProgramModal
                channel={channel} program={program} canRecord formatTimeRange={() => '22:00 - 23:00'}
                onPlay={vi.fn()} onRecordEpisode={onRecordEpisode} onRecordSeries={onRecordSeries} onCancel={vi.fn()}
            />
        );
        const episode = screen.getByRole('button', { name: 'Record this episode' });
        const series = screen.getByRole('button', { name: 'Record series' });

        fireEvent.click(episode);
        fireEvent.click(episode);
        fireEvent.click(series);
        expect(onRecordEpisode).toHaveBeenCalledOnce();
        expect(onRecordSeries).not.toHaveBeenCalled();
        await act(async () => { });
        expect(episode).toHaveAttribute('aria-disabled', 'true');
        expect(series).toHaveAttribute('aria-disabled', 'true');

        await act(async () => {
            answer();
            await Promise.resolve();
        });
        expect(episode).not.toHaveAttribute('aria-disabled');
        expect(series).not.toHaveAttribute('aria-disabled');

        fireEvent.change(screen.getByRole('combobox'), { target: { value: '10' } });
        fireEvent.click(series);
        fireEvent.click(series);
        expect(onRecordSeries).toHaveBeenCalledOnce();
        expect(onRecordSeries).toHaveBeenCalledWith(10);
    });
});
