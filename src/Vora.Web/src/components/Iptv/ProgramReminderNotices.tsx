import { useCallback, useEffect, useState } from 'react';
import type { ProgramReminderVM } from '../../api/Iptv/programReminderService';
import { usePlayer } from '../../contexts/usePlayer';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import { channelPlayable } from '../../utils/playables';
import { reminderDetail, reminderHeadline } from '../../utils/programReminders';
import { secureImageUrl } from '../../utils/secureImageUrl';
import { serverTimeMs } from '../../utils/serverTime';
import { serverVault } from '../../utils/serverVault';

const MOST_SHOWN = 3;
const CHECK_EVERY_MS = 30_000;

export default function ProgramReminderNotices() {
    const { playMedia } = usePlayer();
    const [due, setDue] = useState<ProgramReminderVM[]>([]);
    const [now, setNow] = useState(() => new Date());

    useSignalREvent<ProgramReminderVM>('ProgramReminderDue', useCallback((reminder: ProgramReminderVM) => {
        const arrived = new Date();
        setNow(arrived);
        setDue(prev => [reminder, ...prev.filter(r => r.id !== reminder.id && serverTimeMs(r.endTime) > arrived.getTime())].slice(0, MOST_SHOWN));
    }, []));

    useEffect(() => {
        if (due.length === 0) return;
        const timer = setInterval(() => setNow(new Date()), CHECK_EVERY_MS);
        return () => clearInterval(timer);
    }, [due.length]);

    const shown = due.filter(r => serverTimeMs(r.endTime) > now.getTime());

    const dismiss = (id: string) => setDue(prev => prev.filter(r => r.id !== id));

    const watch = (reminder: ProgramReminderVM) => {
        playMedia(channelPlayable(reminder.channel, reminder.title, serverVault.getActiveServer()?.id));
        dismiss(reminder.id);
    };

    if (shown.length === 0) return null;

    return (
        <div
            role="status"
            aria-live="polite"
            className="pointer-events-none fixed bottom-6 right-6 z-[300] flex w-full max-w-sm flex-col gap-3 max-md:bottom-4 max-md:left-4 max-md:right-4 max-md:max-w-none max-md:w-auto"
        >
            {shown.map(reminder => {
                const logo = secureImageUrl(reminder.channel.logoUrl);
                return (
                    <div
                        key={reminder.id}
                        className="pointer-events-auto flex items-center gap-3 rounded-2xl p-4"
                        style={{
                            background: 'var(--vora-bg-raised)',
                            border: '1px solid var(--vora-border-strong)',
                            boxShadow: 'var(--vora-shadow-overlay)',
                        }}
                    >
                        <div
                            className="flex h-12 w-16 shrink-0 items-center justify-center overflow-hidden rounded-md"
                            style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
                        >
                            {logo ? (
                                <img src={logo} alt="" className="h-full w-full object-contain p-1" />
                            ) : (
                                <span className="text-xs font-semibold" style={{ color: 'var(--vora-text-muted)' }}>{reminder.channel.channelNumber ?? 'TV'}</span>
                            )}
                        </div>
                        <div className="flex min-w-0 flex-1 flex-col">
                            <span className="text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-accent-text)' }}>{reminderHeadline(reminder, now)}</span>
                            <span className="truncate text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{reminder.title}</span>
                            <span className="truncate text-xs" style={{ color: 'var(--vora-text-muted)' }}>{reminderDetail(reminder, now)}</span>
                        </div>
                        <div className="flex shrink-0 flex-col gap-2">
                            <button type="button" className="vora-button-primary cursor-pointer" onClick={() => watch(reminder)}>Watch</button>
                            <button type="button" className="vora-button-secondary cursor-pointer" onClick={() => dismiss(reminder.id)}>Dismiss</button>
                        </div>
                    </div>
                );
            })}
        </div>
    );
}
