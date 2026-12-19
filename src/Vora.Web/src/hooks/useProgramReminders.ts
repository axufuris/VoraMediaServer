import { useCallback, useEffect, useMemo, useState } from 'react';
import { programReminderService, type ProgramReminderVM } from '../api/Iptv/programReminderService';
import { reminderKey } from '../utils/programReminders';
import { useSignalREvent } from './useSignalREvent';

export interface ProgramReminders {
    reminderFor: (externalChannelId: string, startTime: string) => ProgramReminderVM | undefined;
    add: (channelId: string, programId: string) => Promise<ProgramReminderVM>;
    remove: (reminder: ProgramReminderVM) => Promise<void>;
}

export function useProgramReminders(serverId?: string, enabled = true): ProgramReminders {
    const [reminders, setReminders] = useState<ProgramReminderVM[]>([]);
    const [version, setVersion] = useState(0);

    useEffect(() => {
        if (!enabled) return;
        let cancelled = false;
        programReminderService.list(serverId)
            .then(list => { if (!cancelled) setReminders(list); })
            .catch(error => console.warn('Could not load programme reminders', error));
        return () => { cancelled = true; };
    }, [serverId, enabled, version]);

    useSignalREvent('ProgramRemindersUpdated', useCallback(() => setVersion(v => v + 1), []));

    const byKey = useMemo(() => new Map(reminders.map(r => [reminderKey(r.channel.externalChannelId, r.startTime), r])), [reminders]);

    const reminderFor = useCallback(
        (externalChannelId: string, startTime: string) => byKey.get(reminderKey(externalChannelId, startTime)),
        [byKey],
    );

    const add = useCallback(async (channelId: string, programId: string) => {
        const saved = await programReminderService.add(channelId, programId, serverId);
        setReminders(prev => [...prev.filter(r => r.id !== saved.id), saved]);
        return saved;
    }, [serverId]);

    const remove = useCallback(async (reminder: ProgramReminderVM) => {
        await programReminderService.remove(reminder.id, serverId);
        setReminders(prev => prev.filter(r => r.id !== reminder.id));
    }, [serverId]);

    return useMemo(() => ({ reminderFor, add, remove }), [reminderFor, add, remove]);
}
