import { useEffect, useState } from 'react';
import { clientTemplateService, templateErrorMessage, type HolidayTemplateVM, type TemplateScheduleVM } from '../../../api/System/clientTemplateService';
import { Modal } from '../../Common/Modal';
import HealthBadge from '../Primitives/HealthBadge';
import { formatDays, nextHolidayDates, type HolidayDates } from './holidayDates';

interface HolidayDialogProps {
    schedules: TemplateScheduleVM[];
    serverId?: string;
    onClose: () => void;
    /** Something was added, also when a later holiday failed. */
    onAdded: () => void;
}

const isScheduled = (id: string, { start, end }: HolidayDates, schedules: TemplateScheduleVM[]) =>
    schedules.some(s => s.templateId === id && new Date(s.startsAtUtc) < end && new Date(s.endsAtUtc) > start);

export default function HolidayDialog({ schedules, serverId, onClose, onAdded }: HolidayDialogProps) {
    const [now] = useState(() => new Date());
    const [holidays, setHolidays] = useState<HolidayTemplateVM[] | null>(null);
    const [picked, setPicked] = useState<string[]>([]);
    const [isSaving, setIsSaving] = useState(false);
    const [problem, setProblem] = useState<string | null>(null);

    useEffect(() => {
        let cancelled = false;
        clientTemplateService.getHolidays(serverId)
            .then(all => { if (!cancelled) setHolidays(all); })
            .catch(() => { if (!cancelled) setProblem('The holidays could not be loaded. Close this and try again.'); });
        return () => { cancelled = true; };
    }, [serverId]);

    const rows = (holidays ?? []).flatMap(holiday => {
        const dates = nextHolidayDates(holiday.id, now);
        return dates ? [{ holiday, dates, scheduled: isScheduled(holiday.id, dates, schedules) }] : [];
    }).sort((a, b) => a.dates.start.getTime() - b.dates.start.getTime());

    const save = async () => {
        setIsSaving(true);
        setProblem(null);
        let added = false;
        try {
            for (const { holiday, dates } of rows.filter(row => picked.includes(row.holiday.id))) {
                await clientTemplateService.addHoliday(holiday.id, serverId);
                added = true;
                await clientTemplateService.createSchedule({
                    templateId: holiday.id,
                    name: holiday.name,
                    startsAtUtc: dates.start.toISOString(),
                    endsAtUtc: dates.end.toISOString(),
                    priority: 0,
                    enabled: true,
                }, serverId);
                setPicked(ids => ids.filter(id => id !== holiday.id));
            }
            onClose();
        } catch (err) {
            setProblem(templateErrorMessage(err));
            setIsSaving(false);
        }
        if (added) onAdded();
    };

    return (
        <Modal isOpen onClose={onClose} size="2xl" surface="light" label="Add holidays" closeOnBackdropClick={!isSaving}>
            <div className="p-6">
                <h2 className="m-0 mb-1 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Add holidays</h2>
                <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    Everyone on this server sees a holiday's template on every device while it lasts, unless they pick another one. You can change its look, dates and sharing afterward.
                </p>

                {holidays === null && !problem && <div className="vora-skeleton h-64" />}
                <div className="grid max-h-[60vh] grid-cols-1 gap-3 overflow-y-auto sm:grid-cols-2">
                    {rows.map(({ holiday, dates, scheduled }) => {
                        const isPicked = picked.includes(holiday.id);
                        return (
                            <label
                                key={holiday.id}
                                className={`flex gap-3 rounded-lg border p-2 ${scheduled ? 'opacity-60' : 'cursor-pointer'}`}
                                style={{ borderColor: isPicked ? 'var(--vora-accent-500)' : 'var(--vora-border-subtle)' }}
                            >
                                <img src={holiday.thumbnail} alt="" className="h-20 w-36 shrink-0 rounded-md object-cover" />
                                <span className="min-w-0 flex-1 text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                                    <span className="flex items-center justify-between gap-2 text-sm font-semibold" style={{ color: 'var(--vora-text-primary)' }}>
                                        {holiday.name}
                                        {scheduled ? <HealthBadge tone="ok">Scheduled</HealthBadge> : (
                                            <input
                                                type="checkbox"
                                                aria-label={holiday.name}
                                                checked={isPicked}
                                                disabled={isSaving}
                                                onChange={() => setPicked(ids => isPicked ? ids.filter(id => id !== holiday.id) : [...ids, holiday.id])}
                                                className="h-4 w-4 cursor-pointer accent-[var(--vora-accent-500)]"
                                            />
                                        )}
                                    </span>
                                    <span className="mt-0.5 block" style={{ color: 'var(--vora-text-secondary)' }}>{formatDays(dates)}</span>
                                    <span className="mt-1 block">{holiday.description}</span>
                                </span>
                            </label>
                        );
                    })}
                </div>

                {problem && <p role="alert" className="m-0 mt-4 text-sm" style={{ color: 'var(--vora-danger-text)' }}>{problem}</p>}

                <div className="mt-6 flex justify-end gap-2">
                    <button type="button" onClick={onClose} disabled={isSaving} className="vora-button-secondary disabled:opacity-50">Cancel</button>
                    <button type="button" onClick={() => void save()} disabled={isSaving || picked.length === 0} className="vora-button-primary cursor-pointer disabled:opacity-50">
                        {isSaving ? 'Adding…' : picked.length > 1 ? `Add ${picked.length} holidays` : 'Add holiday'}
                    </button>
                </div>
            </div>
        </Modal>
    );
}
