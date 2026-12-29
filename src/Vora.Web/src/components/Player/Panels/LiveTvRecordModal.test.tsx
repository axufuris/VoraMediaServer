import { describe, expect, it, vi } from 'vitest';
import { readFileSync } from 'node:fs';
import { act, fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { useState } from 'react';
import type { IptvChannelVM } from '../../../api/Iptv/iptvAdminService';
import type { IptvProgramDto } from '../../../api/Iptv/iptvClientService';
import LiveTvRecordModal from './LiveTvRecordModal';
import { DialogProvider, useDialog } from '../../../dialogs';
import { appRoot } from '../../../test/appRoot';

const channel = { id: 'c1', name: 'News' } as IptvChannelVM;
const program = { id: 'p1', title: 'Evening News', startTime: '2026-12-29T18:00:00Z', endTime: '2026-12-29T19:00:00Z' } as IptvProgramDto;

function PlayerWithRecord({ onRecordEpisode = vi.fn() }: { onRecordEpisode?: () => void }) {
    const [open, setOpen] = useState(false);
    return (
        <div data-vora-player="" data-vora-full-player="">
            <button type="button">Guide</button>
            <button type="button" onClick={() => setOpen(true)}>Record</button>
            {open && (
                <LiveTvRecordModal
                    channel={channel} program={program} formatTime={() => '18:00'} recordRetention={0} onChangeRetention={vi.fn()}
                    onRecordEpisode={onRecordEpisode} onRecordSeries={vi.fn()} onCancel={() => setOpen(false)}
                />
            )}
        </div>
    );
}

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

    it('opens on Record this episode, as the TV apps do, and gives focus back to Record when Escape closes it', async () => {
        render(<PlayerWithRecord />);
        const record = screen.getByRole('button', { name: 'Record' });

        await userEvent.click(record);
        expect(screen.getByRole('dialog', { name: 'Record Evening News' })).toBeInTheDocument();
        expect(screen.getByRole('button', { name: 'Record this episode' })).toHaveFocus();

        fireEvent.keyDown(window, { key: 'Escape' });
        await act(async () => { });

        expect(screen.queryByRole('dialog')).toBeNull();
        expect(record).toHaveFocus();
    });

    it('gives focus back to Record when Cancel closes it', async () => {
        render(<PlayerWithRecord />);
        const record = screen.getByRole('button', { name: 'Record' });

        await userEvent.click(record);
        await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));

        expect(screen.queryByRole('dialog')).toBeNull();
        expect(record).toHaveFocus();
    });

    it('keeps Tab inside the dialog, round its buttons and the retention list', async () => {
        render(<PlayerWithRecord />, { container: appRoot() });

        await userEvent.click(screen.getByRole('button', { name: 'Record' }));
        const episode = screen.getByRole('button', { name: 'Record this episode' });
        const retention = screen.getByRole('combobox');
        const series = screen.getByRole('button', { name: 'Record series' });
        const cancel = screen.getByRole('button', { name: 'Cancel' });

        await userEvent.tab();
        expect(retention).toHaveFocus();
        await userEvent.tab();
        expect(series).toHaveFocus();
        await userEvent.tab();
        expect(cancel).toHaveFocus();
        await userEvent.tab();
        expect(episode).toHaveFocus();
        await userEvent.tab({ shift: true });
        expect(cancel).toHaveFocus();

        act(() => { screen.getByRole('button', { name: 'Guide' }).focus(); });
        expect(episode).toHaveFocus();
    });

    it('names the retention list by its label', () => {
        render(<PlayerWithRecord />);
        fireEvent.click(screen.getByRole('button', { name: 'Record' }));

        expect(screen.getByLabelText('Series retention')).toBe(screen.getByRole('combobox'));
    });

    it('schedules once however often Record is pressed while the request is out, and holds both record buttons until it answers', async () => {
        let answer: () => void = () => { };
        const onRecordEpisode = vi.fn(() => new Promise<void>(resolve => { answer = resolve; }));
        const onRecordSeries = vi.fn();
        render(
            <LiveTvRecordModal
                channel={channel} program={program} formatTime={() => '18:00'} recordRetention={0} onChangeRetention={vi.fn()}
                onRecordEpisode={onRecordEpisode} onRecordSeries={onRecordSeries} onCancel={vi.fn()}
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
        expect(episode).toHaveFocus();

        await act(async () => {
            answer();
            await Promise.resolve();
        });
        expect(episode).not.toHaveAttribute('aria-disabled');
        fireEvent.click(series);
        expect(onRecordSeries).toHaveBeenCalledOnce();
    });

    it('gives focus to the player once the scheduled alert it closed into is dismissed', async () => {
        function Player() {
            const dialog = useDialog();
            const [open, setOpen] = useState(false);
            return (
                <div data-testid="player" tabIndex={-1} data-vora-player="" data-vora-full-player="">
                    <button type="button" onClick={() => setOpen(true)}>Record</button>
                    {open && (
                        <LiveTvRecordModal
                            channel={channel} program={program} formatTime={() => '18:00'} recordRetention={0} onChangeRetention={vi.fn()}
                            onRecordEpisode={async () => {
                                await Promise.resolve();
                                setOpen(false);
                                await dialog.alert('Episode scheduled for recording.');
                            }}
                            onRecordSeries={vi.fn()} onCancel={() => setOpen(false)}
                        />
                    )}
                </div>
            );
        }
        render(<DialogProvider><Player /></DialogProvider>);

        await userEvent.click(screen.getByRole('button', { name: 'Record' }));
        await userEvent.click(screen.getByRole('button', { name: 'Record this episode' }));
        await act(async () => { });
        expect(screen.getByRole('button', { name: 'OK' })).toHaveFocus();

        await userEvent.click(screen.getByRole('button', { name: 'OK' }));
        await act(async () => { });
        expect(screen.queryByRole('dialog')).toBeNull();
        expect(screen.getByTestId('player')).toHaveFocus();
    });

    it('rests Record this episode as a danger fill, so focus deepens it rather than painting it the accent', () => {
        render(<PlayerWithRecord />);
        fireEvent.click(screen.getByRole('button', { name: 'Record' }));

        const episode = screen.getByRole('button', { name: 'Record this episode' });
        expect(episode).toHaveClass('vora-focus-fill');
        expect(episode).toHaveAttribute('data-filled', 'true');
        expect(episode).toHaveAttribute('data-tone', 'danger');
    });
});
