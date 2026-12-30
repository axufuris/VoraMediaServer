import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import {
    clientTemplateService,
    templateErrorMessage,
    type AdminTemplateVM,
    type TemplateScheduleVM,
    type CreateTemplateScheduleRequest,
} from '../../../api/System/clientTemplateService';
import { useDialog } from '../../../dialogs';
import { BUILT_IN_CLIENT_TEMPLATES } from '../../../theme/builtInClientTemplates';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import HealthBadge from '../../../components/Admin/Primitives/HealthBadge';
import FieldLabel from '../../../components/Admin/Primitives/FieldLabel';
import EmptyState from '../../../components/Admin/Primitives/EmptyState';
import TemplateCard from '../../../components/Admin/Templates/TemplateCard';
import HolidayDialog from '../../../components/Admin/Templates/HolidayDialog';
import TemplateSharingDialog from '../../../components/Admin/Templates/TemplateSharingDialog';
import { sharingSummary } from '../../../components/Admin/Templates/templateSharing';
import { saveFile } from '../../../components/Admin/Integrations/integrations';
import { resolveAdminPath } from '../../../components/Admin/Shell/adminNavData';
import { Modal } from '../../../components/Common/Modal';

interface ScheduleFormState {
    id: string | null;
    templateId: string;
    name: string;
    startsAtLocal: string;
    endsAtLocal: string;
    priority: number;
    enabled: boolean;
}

function emptyForm(defaultTemplateId: string): ScheduleFormState {
    const now = new Date();
    const tomorrow = new Date(now.getTime() + 24 * 60 * 60 * 1000);
    const weekFromNow = new Date(now.getTime() + 8 * 24 * 60 * 60 * 1000);
    return {
        id: null,
        templateId: defaultTemplateId,
        name: '',
        startsAtLocal: toLocalInputValue(tomorrow),
        endsAtLocal: toLocalInputValue(weekFromNow),
        priority: 0,
        enabled: true,
    };
}

function toLocalInputValue(d: Date): string {
    const pad = (n: number) => n.toString().padStart(2, '0');
    return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

function formatRange(startsAtUtc: string, endsAtUtc: string): string {
    const opts: Intl.DateTimeFormatOptions = { weekday: 'short', month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit' };
    return `${new Date(startsAtUtc).toLocaleString(undefined, opts)} → ${new Date(endsAtUtc).toLocaleString(undefined, opts)}`;
}

function bucket(s: TemplateScheduleVM, now: Date): 'active' | 'upcoming' | 'past' | 'disabled' {
    if (!s.enabled) return 'disabled';
    const start = new Date(s.startsAtUtc);
    const end = new Date(s.endsAtUtc);
    if (now < start) return 'upcoming';
    if (now >= end) return 'past';
    return 'active';
}

export default function AdminTemplateSchedulesPage() {
    const dialog = useDialog();
    const navigate = useNavigate();
    const { serverId } = useParams<{ serverId?: string }>();

    const [templates, setTemplates] = useState<AdminTemplateVM[]>([]);
    const [schedules, setSchedules] = useState<TemplateScheduleVM[]>([]);
    const [defaultId, setDefaultId] = useState<string>('vora-cinema');
    const [isLoading, setIsLoading] = useState(true);
    const [busyId, setBusyId] = useState<string | null>(null);
    const [sharingItem, setSharingItem] = useState<AdminTemplateVM | null>(null);
    const [addingHolidays, setAddingHolidays] = useState(false);
    const importInput = useRef<HTMLInputElement>(null);

    const [isFormOpen, setIsFormOpen] = useState(false);
    const [form, setForm] = useState<ScheduleFormState>(() => emptyForm('vora-cinema'));
    const [submittingForm, setSubmittingForm] = useState(false);

    const loadAll = useCallback(async () => {
        try {
            const [tpls, schs, def] = await Promise.all([
                clientTemplateService.getAdminTemplates(serverId),
                clientTemplateService.getSchedules(serverId),
                clientTemplateService.getDefault(serverId),
            ]);
            setTemplates(tpls);
            setSchedules(schs);
            setDefaultId(def);
        } catch (err) {
            console.error('Failed to load template admin data', err);
        } finally {
            setIsLoading(false);
        }
    }, [serverId]);

    useEffect(() => {
        void loadAll();
    }, [loadAll]);

    const run = async (id: string, failure: string, work: () => Promise<void>) => {
        setBusyId(id);
        try {
            await work();
        } catch (err) {
            console.error(failure, err);
            await dialog.alert({ title: failure, message: templateErrorMessage(err), tone: 'danger' });
        } finally {
            setBusyId(null);
        }
    };

    const openEditor = (id: string) => navigate(resolveAdminPath(`/admin/client-templates/${encodeURIComponent(id)}`, serverId));

    const showSharing = ({ template, sharing }: AdminTemplateVM) =>
        setTemplates(prev => prev.map(item => item.template.id === template.id ? { ...item, sharing } : item));

    const handleSetDefault = async ({ template, sharing }: AdminTemplateVM) => {
        const isForEveryone = template.isBuiltIn || sharing.everyone;
        const ok = isForEveryone || await dialog.confirm({
            title: `Share ${template.name} with everyone?`,
            message: 'It is limited to certain people now. The default is what everybody sees until they pick a template, so it has to be shared with everyone.',
            confirmText: 'Share and set as default',
        });
        if (ok) await run(template.id, 'Could not set the default', async () => {
            if (!isForEveryone) showSharing(await clientTemplateService.setSharing(template.id, { ...sharing, everyone: true }, serverId));
            await clientTemplateService.setDefault(template.id, serverId);
            setDefaultId(template.id);
        });
    };

    const handleCopy = async (item?: AdminTemplateVM) => {
        const name = await dialog.prompt({
            title: item ? `Copy ${item.template.name}` : 'New template',
            message: item
                ? 'Name the copy. Only admins see it until you share it.'
                : 'Name the template. It starts out looking like Vora Cinema, and only admins see it until you share it.',
            defaultValue: item ? `${item.template.name} copy` : '',
            placeholder: 'Summer',
            confirmText: 'Create',
        });
        if (!name?.trim()) return;
        await run(item?.template.id ?? '', 'Could not create the template', async () => {
            const created = item && !item.template.isBuiltIn
                ? await clientTemplateService.copy(item.template.id, name.trim(), serverId)
                : await clientTemplateService.create({
                    name: name.trim(),
                    version: '1.0.0',
                    extends: item?.template.id ?? BUILT_IN_CLIENT_TEMPLATES[0].id,
                    tokens: { colors: {} },
                }, serverId);
            openEditor(created.template.id);
        });
    };

    const handleExport = ({ template }: AdminTemplateVM) => run(template.id, 'Could not export the template', async () => {
        saveFile(await clientTemplateService.exportTemplate(template.id, serverId), `${template.id}.zip`);
    });

    const handleImport = (file: File) => run('', 'Could not import the template', async () => {
        const imported = await clientTemplateService.importTemplate(file, serverId);
        await loadAll();
        await dialog.alert({ title: `${imported.template.name} imported`, message: 'Only admins see it until you share it.', tone: 'success' });
    });

    const handleDeleteTemplate = async ({ template }: AdminTemplateVM) => {
        const ok = await dialog.confirm({
            title: `Delete ${template.name}?`,
            message: 'Its pictures are deleted too. Anyone who uses it goes back to the server default.',
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (ok) await run(template.id, 'Could not delete the template', async () => {
            await clientTemplateService.remove(template.id, serverId);
            await loadAll();
        });
    };

    const openCreate = () => {
        setForm(emptyForm(defaultId));
        setIsFormOpen(true);
    };

    const openEdit = (s: TemplateScheduleVM) => {
        setForm({
            id: s.id,
            templateId: s.templateId,
            name: s.name,
            startsAtLocal: toLocalInputValue(new Date(s.startsAtUtc)),
            endsAtLocal: toLocalInputValue(new Date(s.endsAtUtc)),
            priority: s.priority,
            enabled: s.enabled,
        });
        setIsFormOpen(true);
    };

    const handleDelete = async (s: TemplateScheduleVM) => {
        const ok = await dialog.confirm({
            title: `Delete "${s.name}"?`,
            message: 'This schedule will be removed. Profiles with overrides tied to it will revert to their personal defaults.',
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (!ok) return;
        try {
            await clientTemplateService.deleteSchedule(s.id, serverId);
            setSchedules(prev => prev.filter(x => x.id !== s.id));
        } catch (err) {
            console.error('Failed to delete schedule', err);
            await dialog.alert({ title: 'Delete failed', message: 'Please try again.', tone: 'danger' });
        }
    };

    const handleSubmitForm = async () => {
        const startsAtUtc = new Date(form.startsAtLocal).toISOString();
        const endsAtUtc = new Date(form.endsAtLocal).toISOString();
        if (!form.templateId) { await dialog.alert({ title: 'Template required', message: 'Pick a template to schedule.', tone: 'danger' }); return; }
        if (!form.name.trim()) { await dialog.alert({ title: 'Name required', message: 'Give the schedule a short name like "Thanksgiving".', tone: 'danger' }); return; }
        if (new Date(endsAtUtc) <= new Date(startsAtUtc)) { await dialog.alert({ title: 'End must be after start', message: 'Pick an end time after the start time.', tone: 'danger' }); return; }

        const payload: CreateTemplateScheduleRequest = {
            templateId: form.templateId,
            name: form.name.trim(),
            startsAtUtc,
            endsAtUtc,
            priority: form.priority,
            enabled: form.enabled,
        };

        setSubmittingForm(true);
        try {
            if (form.id) {
                const updated = await clientTemplateService.updateSchedule(form.id, payload, serverId);
                setSchedules(prev => prev.map(s => s.id === updated.id ? updated : s));
            } else {
                const created = await clientTemplateService.createSchedule(payload, serverId);
                setSchedules(prev => [...prev, created]);
            }
            setIsFormOpen(false);
        } catch (err) {
            console.error('Failed to save schedule', err);
            await dialog.alert({ title: 'Could not save schedule', message: 'Please try again.', tone: 'danger' });
        } finally {
            setSubmittingForm(false);
        }
    };

    const now = useMemo(() => new Date(), []);
    const grouped = useMemo(() => {
        const groups: Record<'active' | 'upcoming' | 'past' | 'disabled', TemplateScheduleVM[]> = { active: [], upcoming: [], past: [], disabled: [] };
        for (const s of schedules) groups[bucket(s, now)].push(s);
        for (const key of ['active', 'upcoming', 'past', 'disabled'] as const) {
            groups[key].sort((a, b) => new Date(a.startsAtUtc).getTime() - new Date(b.startsAtUtc).getTime());
        }
        return groups;
    }, [schedules, now]);

    const renderScheduleCard = (s: TemplateScheduleVM, status: 'active' | 'upcoming' | 'past' | 'disabled') => {
        const tone = status === 'active' ? 'ok' : status === 'upcoming' ? 'info' : status === 'disabled' ? 'neutral' : 'neutral';
        const label = status === 'active' ? 'Active now' : status === 'upcoming' ? 'Upcoming' : status === 'past' ? 'Ended' : 'Disabled';
        const scheduled = templates.find(t => t.template.id === s.templateId);
        const templateName = scheduled?.template.name ?? s.templateId;
        return (
            <div key={s.id} className="vora-card p-5">
                <div className="mb-2 flex items-start justify-between gap-3">
                    <div>
                        <h3 className="m-0 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>{s.name}</h3>
                        <p className="m-0 mt-0.5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>{templateName}</p>
                    </div>
                    <div className="flex flex-wrap gap-1.5">
                        <HealthBadge tone={tone}>{label}</HealthBadge>
                        {s.templateMissing && <HealthBadge tone="warn">Template missing</HealthBadge>}
                    </div>
                </div>
                <p className="m-0 text-xs" style={{ color: 'var(--vora-text-secondary)' }}>{formatRange(s.startsAtUtc, s.endsAtUtc)}</p>
                <p className="m-0 mt-1 text-xs" style={{ color: 'var(--vora-text-muted)' }}>Priority {s.priority}</p>
                {scheduled && !scheduled.sharing.everyone && (
                    <p className="m-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{sharingSummary(scheduled.sharing)} Everyone else keeps their usual template.</p>
                )}
                <div className="mt-4 flex justify-end gap-2 border-t pt-3" style={{ borderColor: 'var(--vora-border-subtle)' }}>
                    <button type="button" onClick={() => openEdit(s)} className="vora-button-secondary cursor-pointer text-xs">Edit</button>
                    <button type="button" onClick={() => handleDelete(s)} className="vora-button-secondary cursor-pointer text-xs" style={{ color: 'var(--vora-danger-text)' }}>Delete</button>
                </div>
            </div>
        );
    };

    const scheduledTemplate = templates.find(({ template }) => template.id === form.templateId);

    const headerActions = (
        <>
            <button type="button" onClick={() => importInput.current?.click()} disabled={busyId !== null} className="vora-button-secondary cursor-pointer disabled:opacity-50">Import</button>
            <input
                ref={importInput}
                type="file"
                accept=".zip,application/zip"
                aria-label="Template file to import"
                hidden
                onChange={e => {
                    const file = e.target.files?.[0];
                    e.target.value = '';
                    if (file) void handleImport(file);
                }}
            />
            <button type="button" onClick={() => void handleCopy()} disabled={busyId !== null} className="vora-button-primary cursor-pointer disabled:opacity-50">New template</button>
        </>
    );

    return (
        <div data-vora-page="" className="min-h-full pb-16">
            <PageHeader
                title="Client templates"
                description="Make templates, pick who can use them, and schedule them for a season."
                actions={headerActions}
            />

            <div className="px-8 max-md:px-4 pt-6">
                <section className="mb-8">
                    <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Templates</h2>
                    <p className="m-0 mb-4 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                        The default is what a profile sees until it picks a template of its own. A template you make is only seen by admins until you share it.
                    </p>
                    {isLoading ? (
                        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                            {[1, 2, 3].map(i => <div key={i} className="vora-skeleton h-32" />)}
                        </div>
                    ) : (
                        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                            {templates.map(item => (
                                <TemplateCard
                                    key={item.template.id}
                                    item={item}
                                    isDefault={item.template.id === defaultId}
                                    isBusy={busyId !== null}
                                    onSetDefault={() => void handleSetDefault(item)}
                                    onEdit={() => openEditor(item.template.id)}
                                    onCopy={() => void handleCopy(item)}
                                    onShare={() => setSharingItem(item)}
                                    onExport={() => void handleExport(item)}
                                    onDelete={() => void handleDeleteTemplate(item)}
                                />
                            ))}
                        </div>
                    )}
                </section>

                <section>
                    <div className="mb-4 flex items-center justify-between gap-3">
                        <h2 className="m-0 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Schedules</h2>
                        <div className="flex flex-wrap justify-end gap-2">
                            <button type="button" onClick={() => setAddingHolidays(true)} disabled={isLoading} className="vora-button-secondary cursor-pointer disabled:opacity-50">Add holidays</button>
                            <button type="button" onClick={openCreate} className="vora-button-secondary cursor-pointer">New schedule</button>
                        </div>
                    </div>
                    {isLoading ? (
                        <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                            {[1, 2, 3].map(i => <div key={i} className="vora-skeleton h-32" />)}
                        </div>
                    ) : schedules.length === 0 ? (
                        <EmptyState
                            title="No schedules yet"
                            description="Add holidays that come with their own templates, or schedule any template for a date range. A profile can pick a different template; it goes back to its usual one when the schedule ends."
                            actionLabel="Add holidays"
                            onAction={() => setAddingHolidays(true)}
                        />
                    ) : (
                        <div className="space-y-8">
                            {grouped.active.length > 0 && (
                                <div>
                                    <h3 className="m-0 mb-3 text-xs font-semibold uppercase tracking-widest" style={{ color: 'var(--vora-success-text)' }}>Active now</h3>
                                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                                        {grouped.active.map(s => renderScheduleCard(s, 'active'))}
                                    </div>
                                </div>
                            )}
                            {grouped.upcoming.length > 0 && (
                                <div>
                                    <h3 className="m-0 mb-3 text-xs font-semibold uppercase tracking-widest" style={{ color: 'var(--vora-info-text)' }}>Upcoming</h3>
                                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                                        {grouped.upcoming.map(s => renderScheduleCard(s, 'upcoming'))}
                                    </div>
                                </div>
                            )}
                            {grouped.disabled.length > 0 && (
                                <div>
                                    <h3 className="m-0 mb-3 text-xs font-semibold uppercase tracking-widest" style={{ color: 'var(--vora-text-muted)' }}>Disabled</h3>
                                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                                        {grouped.disabled.map(s => renderScheduleCard(s, 'disabled'))}
                                    </div>
                                </div>
                            )}
                            {grouped.past.length > 0 && (
                                <div>
                                    <h3 className="m-0 mb-3 text-xs font-semibold uppercase tracking-widest" style={{ color: 'var(--vora-text-muted)' }}>Past</h3>
                                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
                                        {grouped.past.map(s => renderScheduleCard(s, 'past'))}
                                    </div>
                                </div>
                            )}
                        </div>
                    )}
                </section>
            </div>

            {addingHolidays && (
                <HolidayDialog schedules={schedules} serverId={serverId} onClose={() => setAddingHolidays(false)} onAdded={() => void loadAll()} />
            )}

            {sharingItem && (
                <TemplateSharingDialog
                    item={sharingItem}
                    isDefault={sharingItem.template.id === defaultId}
                    serverId={serverId}
                    onClose={() => setSharingItem(null)}
                    onSaved={saved => {
                        showSharing(saved);
                        setSharingItem(null);
                    }}
                />
            )}

            <Modal
                isOpen={isFormOpen}
                onClose={() => { if (!submittingForm) setIsFormOpen(false); }}
                size="lg"
                surface="light"
                closeOnBackdropClick={!submittingForm}
            >
                <div className="p-6">
                    <h2 className="m-0 mb-1 text-xl font-semibold" style={{ color: 'var(--vora-text-primary)' }}>
                        {form.id ? 'Edit schedule' : 'New schedule'}
                    </h2>
                    <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                        Apply a template across all profiles for a window of time. Times are stored in UTC; the inputs below use your local time zone.
                    </p>

                    <div className="grid grid-cols-1 gap-4 md:grid-cols-2">
                        <div className="md:col-span-2">
                            <FieldLabel htmlFor="schedule-name" info="People see this name in their template settings while the schedule is running.">Name</FieldLabel>
                            <input
                                id="schedule-name"
                                type="text"
                                value={form.name}
                                onChange={e => setForm({ ...form, name: e.target.value })}
                                placeholder='e.g. "Thanksgiving 2026"'
                                className="vora-input w-full"
                            />
                        </div>
                        <div>
                            <FieldLabel htmlFor="schedule-template" info="The template everyone sees while the schedule runs. Someone who picks another one keeps it until the schedule ends.">Template</FieldLabel>
                            <select
                                id="schedule-template"
                                value={form.templateId}
                                onChange={e => setForm({ ...form, templateId: e.target.value })}
                                className="vora-input w-full cursor-pointer"
                            >
                                {templates.map(({ template }) => <option key={template.id} value={template.id}>{template.name}</option>)}
                            </select>
                            {scheduledTemplate && !scheduledTemplate.sharing.everyone && (
                                <p className="m-0 mt-1 text-[11px]" style={{ color: 'var(--vora-text-muted)' }}>
                                    {sharingSummary(scheduledTemplate.sharing)} Everyone else keeps their usual template.
                                </p>
                            )}
                        </div>
                        <div>
                            <FieldLabel htmlFor="schedule-priority" info="Only matters when two schedules run at the same time. If both have the same number, the one that starts later is used.">Priority</FieldLabel>
                            <input
                                id="schedule-priority"
                                type="number"
                                value={form.priority}
                                onChange={e => setForm({ ...form, priority: parseInt(e.target.value, 10) || 0 })}
                                className="vora-input w-full"
                            />
                            <p className="m-0 mt-1 text-[11px]" style={{ color: 'var(--vora-text-muted)' }}>Higher priority wins when ranges overlap.</p>
                        </div>
                        <div>
                            <FieldLabel htmlFor="schedule-starts" info="When the template appears, in your own time zone. Open apps change by themselves.">Starts</FieldLabel>
                            <input
                                id="schedule-starts"
                                type="datetime-local"
                                value={form.startsAtLocal}
                                onChange={e => setForm({ ...form, startsAtLocal: e.target.value })}
                                className="vora-input w-full"
                            />
                        </div>
                        <div>
                            <FieldLabel htmlFor="schedule-ends" info="When everyone goes back to the template they had before. The schedule runs once, so add a new one for next year.">Ends</FieldLabel>
                            <input
                                id="schedule-ends"
                                type="datetime-local"
                                value={form.endsAtLocal}
                                onChange={e => setForm({ ...form, endsAtLocal: e.target.value })}
                                className="vora-input w-full"
                            />
                        </div>
                        <div className="md:col-span-2">
                            <label className="flex cursor-pointer items-center gap-3">
                                <input
                                    type="checkbox"
                                    checked={form.enabled}
                                    onChange={e => setForm({ ...form, enabled: e.target.checked })}
                                    className="h-4 w-4 cursor-pointer accent-[var(--vora-accent-500)]"
                                />
                                <span className="text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>Enabled</span>
                                <span className="text-xs" style={{ color: 'var(--vora-text-muted)' }}>If off, this schedule never activates.</span>
                            </label>
                        </div>
                    </div>

                    <div className="mt-6 flex justify-end gap-2">
                        <button
                            type="button"
                            onClick={() => setIsFormOpen(false)}
                            disabled={submittingForm}
                            className="vora-button-secondary cursor-pointer disabled:opacity-50"
                        >
                            Cancel
                        </button>
                        <button
                            type="button"
                            onClick={handleSubmitForm}
                            disabled={submittingForm}
                            className="vora-button-primary cursor-pointer disabled:opacity-50"
                        >
                            {submittingForm ? 'Saving…' : form.id ? 'Save changes' : 'Create schedule'}
                        </button>
                    </div>
                </div>
            </Modal>
        </div>
    );
}
