import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { clientTemplateService, templateErrorMessage, type AdminTemplateVM, type TemplateCheckVM } from '../../../api/System/clientTemplateService';
import { useDialog } from '../../../dialogs';
import { completeCustomTemplate } from '../../../theme/builtInClientTemplates';
import { colorFamily } from '../../../theme/templateColors';
import { isToken, readSetting, withSetting } from '../../../theme/templateDraft';
import type { BackgroundSlot, PartialThemeManifest, TemplateDevice } from '../../../theme/types';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import WithInfo from '../../../components/Admin/Primitives/WithInfo';
import EmptyState from '../../../components/Admin/Primitives/EmptyState';
import { resolveAdminPath } from '../../../components/Admin/Shell/adminNavData';
import { TabStrip } from '../../../components/Client/Primitives/Tabs';
import TemplateFieldControl from '../../../components/Admin/Templates/TemplateFieldControl';
import TemplatePictures from '../../../components/Admin/Templates/TemplatePictures';
import TemplatePreviewFrame from '../../../components/Admin/Templates/TemplatePreviewFrame';
import TemplatePreviewScreen, { type PreviewPage } from '../../../components/Admin/Templates/TemplatePreviewScreen';
import { asSeenOn, menuCanOpen, menuHides, menuStartsOpen } from '../../../components/Admin/Templates/previewDevice';
import { FIELD_SECTIONS, PICTURE_SLOTS, type PictureSlot, type TemplateField } from '../../../components/Admin/Templates/templateFields';

const CHECK_DELAY_MS = 500;
const DEVICES: Record<TemplateDevice, { label: string; width: number; height: number }> = {
    web: { label: 'Web', width: 1280, height: 860 },
    tv: { label: 'TV', width: 1280, height: 720 },
    tablet: { label: 'Tablet', width: 834, height: 860 },
    phone: { label: 'Phone', width: 390, height: 844 },
};
const PREVIEW_PAGES: Record<PreviewPage, string> = {
    home: 'Home',
    library: 'Library',
    title: 'A title',
    season: 'A season',
    menus: 'Menus and messages',
    signIn: 'Sign-in',
};
/** The preview pages that show each picture. */
const PICTURE_PAGES: Record<PictureSlot, PreviewPage[]> = {
    canvas: ['home', 'library', 'menus'],
    titlePage: ['title', 'season'],
    loginCanvas: ['signIn'],
};
const SECTION_TABS = [
    { key: 'details', label: 'Details' },
    ...FIELD_SECTIONS.map(({ key, label }) => ({ key, label })),
    { key: 'pictures', label: 'Pictures' },
];

export default function AdminTemplateEditorPage() {
    const { serverId, templateId = '' } = useParams<{ serverId?: string; templateId: string }>();
    const [item, setItem] = useState<AdminTemplateVM | null>(null);
    const [isMissing, setIsMissing] = useState(false);
    const navigate = useNavigate();
    const backToList = useCallback(() => navigate(resolveAdminPath('/admin/client-templates', serverId)), [navigate, serverId]);

    useEffect(() => {
        clientTemplateService.getAdminTemplate(templateId, serverId).then(setItem, (err: unknown) => {
            console.error('Failed to load the template', err);
            setIsMissing(true);
        });
    }, [templateId, serverId]);

    if (isMissing || (item && (!item.canEdit || !item.manifest))) {
        return (
            <EmptyState
                title={isMissing ? 'This template could not be opened' : 'This template cannot be changed'}
                description={isMissing ? 'It may have been deleted.' : 'Copy it and change the copy.'}
                actionLabel="Back to templates"
                onAction={backToList}
            />
        );
    }
    if (!item?.manifest) return <div className="vora-skeleton m-8 h-96" />;
    return (
        <TemplateEditor
            key={item.template.id}
            manifest={item.manifest}
            revision={item.template.revision}
            serverId={serverId}
            onSaved={setItem}
            onBack={backToList}
        />
    );
}

function TemplateEditor({ manifest, revision, serverId, onSaved, onBack }: {
    manifest: PartialThemeManifest;
    revision: string | null | undefined;
    serverId?: string;
    onSaved: (item: AdminTemplateVM) => void;
    onBack: () => void;
}) {
    const dialog = useDialog();
    const [draft, setDraft] = useState(manifest);
    const [check, setCheck] = useState<TemplateCheckVM | null>(null);
    const [isSaving, setIsSaving] = useState(false);
    const [section, setSection] = useState(SECTION_TABS[0].key);
    const [device, setDevice] = useState<TemplateDevice>('web');
    const [previewPage, setPreviewPage] = useState<PreviewPage>('home');

    const [menuChoice, setMenuChoice] = useState<{ view: string; isOpen: boolean } | null>(null);

    const isChanged = draft !== manifest;
    const complete = useMemo(() => completeCustomTemplate(draft, clientTemplateService.assetsBaseUrl(draft.id, serverId)), [draft, serverId]);
    const shown = useMemo(() => asSeenOn(complete, device), [complete, device]);

    useEffect(() => {
        let cancelled = false;
        const timer = window.setTimeout(() => {
            clientTemplateService.check(draft, serverId)
                .then(result => { if (!cancelled) setCheck(result); })
                .catch(err => console.warn('Failed to check the template', err));
        }, CHECK_DELAY_MS);
        return () => {
            cancelled = true;
            window.clearTimeout(timer);
        };
    }, [draft, serverId]);

    useEffect(() => {
        if (!isChanged) return;
        const warn = (e: BeforeUnloadEvent) => e.preventDefault();
        window.addEventListener('beforeunload', warn);
        return () => window.removeEventListener('beforeunload', warn);
    }, [isChanged]);

    const change = (path: string, value: unknown) => setDraft(current => withSetting(current, path, value));

    const changeField = (field: TemplateField, value: unknown) => {
        if (field.path === 'style.surfaces.look') setPreviewPage('menus');
        const back = (path: string) => isToken(path) ? readSetting(manifest, path) : undefined;
        if (field.kind !== 'color' || !field.main) return change(field.path, value ?? back(field.path));
        const family = colorFamily(field.main, (value as string | undefined) ?? complete.tokens.colors[field.main], complete.tokens.colors);
        setDraft(current => {
            let next = current;
            for (const [name, shade] of Object.entries(family.colors)) next = withSetting(next, `tokens.colors.${name}`, value === undefined ? back(`tokens.colors.${name}`) : shade);
            for (const [name, shade] of Object.entries(family.misc ?? {})) next = withSetting(next, `tokens.misc.${name}`, value === undefined ? back(`tokens.misc.${name}`) : shade);
            return next;
        });
    };

    const changePicture = (slot: PictureSlot, value: BackgroundSlot | undefined) => {
        change(`backgrounds.${slot}`, value);
        if (!PICTURE_PAGES[slot].includes(previewPage)) setPreviewPage(PICTURE_PAGES[slot][0]);
    };

    const upload = async (file: File): Promise<string | null> => {
        try {
            return await clientTemplateService.addPicture(draft.id, file, serverId);
        } catch (err) {
            await dialog.alert({ title: 'Could not add the picture', message: templateErrorMessage(err), tone: 'danger' });
            return null;
        }
    };

    const show = (item: AdminTemplateVM) => {
        onSaved(item);
        if (item.manifest) setDraft(item.manifest);
    };

    const save = async () => {
        setIsSaving(true);
        try {
            show(await clientTemplateService.update(draft.id, draft, revision, serverId));
        } catch (err) {
            if ((err as { response?: { status?: number } }).response?.status !== 409) {
                await dialog.alert({ title: 'Could not save the template', message: templateErrorMessage(err), tone: 'danger' });
                return;
            }
            const reload = await dialog.confirm({
                title: 'Someone else changed this template',
                message: 'It was saved from another window after you opened it. Load the newer one? Your changes here are lost.',
                confirmText: 'Load the newer one',
                cancelText: 'Keep mine open',
            });
            if (reload) show(await clientTemplateService.getAdminTemplate(draft.id, serverId));
        } finally {
            setIsSaving(false);
        }
    };

    const leave = async () => {
        const ok = !isChanged || await dialog.confirm({
            title: 'Leave without saving?',
            message: 'Your changes to this template are lost.',
            confirmText: 'Leave',
            tone: 'danger',
        });
        if (ok) onBack();
    };

    // Another device or menu size starts again from what that one normally does.
    const menuView = `${device}:${shown.style?.navigation?.size ?? ''}:${shown.style?.navigation?.autoHide ?? ''}`;
    const canOpenMenu = menuCanOpen(shown);
    const isMenuOpen = canOpenMenu && (menuChoice?.view === menuView ? menuChoice.isOpen : menuStartsOpen(shown, device));
    const setMenuOpen = (isOpen: boolean) => setMenuChoice({ view: menuView, isOpen });

    const openSection = FIELD_SECTIONS.find(({ key }) => key === section);
    const { width, height } = DEVICES[device];

    return (
        <div data-vora-page="" className="min-h-full pb-16">
            <PageHeader
                title={draft.name || 'Template'}
                description="Every change shows in the preview at once. People see it after you save."
                actions={(
                    <>
                        <button type="button" onClick={() => void leave()} className="vora-button-secondary">Back</button>
                        <button
                            type="button"
                            onClick={() => void save()}
                            disabled={!isChanged || isSaving || Boolean(check?.problem)}
                            className="vora-button-primary cursor-pointer disabled:opacity-50"
                        >
                            {isSaving ? 'Saving…' : 'Save'}
                        </button>
                    </>
                )}
            />

            <div className="grid grid-cols-1 gap-6 px-8 pt-6 max-md:px-4 xl:grid-cols-[minmax(0,34rem)_minmax(0,1fr)]">
                <div className="min-w-0">
                    <TabStrip tabs={SECTION_TABS} active={section} onChange={setSection} size="sm" className="flex-wrap" />

                    {check && (check.problem || check.warnings.length > 0) && (
                        <ul
                            role="status"
                            className="m-0 mt-4 list-none space-y-1 rounded-lg p-3 text-sm"
                            style={check.problem
                                ? { background: 'var(--vora-danger-soft)', color: 'var(--vora-danger-text)' }
                                : { background: 'var(--vora-warning-soft)', color: 'var(--vora-warning-text)' }}
                        >
                            {(check.problem ? [check.problem] : check.warnings).map(text => <li key={text}>{text}</li>)}
                        </ul>
                    )}

                    <div className="vora-card mt-4 p-5">
                        {section === 'details' && (
                            <div className="space-y-4">
                                <label className="block text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>
                                    Name
                                    <input value={draft.name} maxLength={60} onChange={e => change('name', e.target.value)} className="vora-input mt-1" />
                                </label>
                                <label className="block text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>
                                    Description
                                    <textarea value={draft.description ?? ''} maxLength={300} rows={3} onChange={e => change('description', e.target.value || undefined)} className="vora-input mt-1" />
                                </label>
                            </div>
                        )}

                        {openSection && (
                            <>
                                <p className="m-0 text-sm" style={{ color: 'var(--vora-text-muted)' }}>{openSection.intro}</p>
                                {openSection.groups.map((group, index) => (
                                    <section key={group.title ?? index} className="mt-5">
                                        {group.title && (
                                            <WithInfo label={group.title} info={group.info}>
                                                <h3 className="m-0 mb-1 text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>{group.title}</h3>
                                            </WithInfo>
                                        )}
                                        {group.fields.map(field => (
                                            <TemplateFieldControl key={field.path} field={field} draft={draft} saved={manifest} complete={complete} onChange={value => changeField(field, value)} />
                                        ))}
                                    </section>
                                ))}
                            </>
                        )}

                        {section === 'pictures' && (
                            <TemplatePictures
                                slots={PICTURE_SLOTS}
                                intro="Each one is shown behind the page on every device, never while something plays."
                                wideScreen="TV"
                                draft={draft}
                                complete={complete}
                                onUpload={upload}
                                onChange={changePicture}
                            />
                        )}
                    </div>
                </div>

                <div className="min-w-0">
                    <div className="sticky top-28 max-xl:static">
                        <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
                            <TabStrip
                                size="sm"
                                className="flex-wrap"
                                active={device}
                                onChange={setDevice}
                                tabs={(Object.keys(DEVICES) as TemplateDevice[]).map(key => ({ key, label: DEVICES[key].label }))}
                            />
                            <TabStrip
                                size="sm"
                                className="flex-wrap"
                                active={previewPage}
                                onChange={setPreviewPage}
                                tabs={(Object.keys(PREVIEW_PAGES) as PreviewPage[]).map(key => ({ key, label: PREVIEW_PAGES[key] }))}
                            />
                            {/* Keeps its room when it has nothing to do, so the other buttons stay where they are. */}
                            <div className={previewPage === 'signIn' || !canOpenMenu ? 'invisible' : undefined}>
                                <TabStrip
                                    size="sm"
                                    className="flex-wrap"
                                    active={isMenuOpen ? 'open' : 'folded'}
                                    onChange={key => setMenuOpen(key === 'open')}
                                    tabs={[{ key: 'folded', label: device === 'phone' || device === 'tablet' || menuHides(shown) ? 'Menu hidden' : 'Menu folded' }, { key: 'open', label: 'Menu open' }]}
                                />
                            </div>
                        </div>
                        <TemplatePreviewFrame manifest={shown} width={width} height={height} fills={device === 'web'}>
                            <TemplatePreviewScreen manifest={shown} page={previewPage} device={device} isMenuOpen={isMenuOpen} onToggleMenu={() => setMenuOpen(!isMenuOpen)} />
                        </TemplatePreviewFrame>
                        <p className="m-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                            Drawn with the web app&apos;s own parts. TV, tablet and phone apps use the same settings, and their pages are laid out a little differently.
                        </p>
                    </div>
                </div>
            </div>
        </div>
    );
}
