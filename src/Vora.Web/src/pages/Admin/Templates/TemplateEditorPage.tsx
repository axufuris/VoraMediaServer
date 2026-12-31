import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { clientTemplateService, type AdminTemplateVM } from '../../../api/System/clientTemplateService';
import { completeCustomTemplate } from '../../../theme/builtInClientTemplates';
import type { BackgroundSlot, PartialThemeManifest, TemplateDevice } from '../../../theme/types';
import EmptyState from '../../../components/Admin/Primitives/EmptyState';
import { resolveAdminPath } from '../../../components/Admin/Shell/adminNavData';
import { TabStrip } from '../../../components/Client/Primitives/Tabs';
import ManifestEditor from '../../../components/Admin/Templates/ManifestEditor';
import TemplatePictures from '../../../components/Admin/Templates/TemplatePictures';
import TemplatePreviewFrame from '../../../components/Admin/Templates/TemplatePreviewFrame';
import TemplatePreviewScreen from '../../../components/Admin/Templates/TemplatePreviewScreen';
import { asSeenOn, isHandheld, menuCanOpen, menuHides, menuStartsOpen, pageHasMenu, type PreviewPage } from '../../../components/Admin/Templates/previewDevice';
import { FIELD_SECTIONS, PICTURE_SLOTS, type PictureSlot } from '../../../components/Admin/Templates/templateFields';
import { useManifestDraft, type ManifestStore, type SavedManifest } from '../../../components/Admin/Templates/useManifestDraft';

const DEVICES: Record<TemplateDevice, { label: string; width: number; height: number; maxScale?: number }> = {
    web: { label: 'Web', width: 1280, height: 860 },
    tv: { label: 'TV', width: 960, height: 540, maxScale: 4 / 3 },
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
const toSaved = ({ manifest, template }: AdminTemplateVM): SavedManifest => ({ manifest, revision: template.revision });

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
            onBack={backToList}
        />
    );
}

function TemplateEditor({ manifest, revision, serverId, onBack }: {
    manifest: PartialThemeManifest;
    revision: string | null | undefined;
    serverId?: string;
    onBack: () => void;
}) {
    const store = useMemo<ManifestStore>(() => ({
        check: draft => clientTemplateService.check(draft, serverId),
        load: async id => toSaved(await clientTemplateService.getAdminTemplate(id, serverId)),
        update: async (id, draft, opened) => toSaved(await clientTemplateService.update(id, draft, opened, serverId)),
        addPicture: (id, file) => clientTemplateService.addPicture(id, file, serverId),
        complete: draft => completeCustomTemplate(draft, clientTemplateService.assetsBaseUrl(draft.id, serverId)),
    }), [serverId]);
    const editor = useManifestDraft({ noun: 'template', manifest, revision, store, onBack });
    const [device, setDevice] = useState<TemplateDevice>('web');
    const [previewPage, setPreviewPage] = useState<PreviewPage>('home');
    const [menuChoice, setMenuChoice] = useState<{ view: string; isOpen: boolean } | null>(null);
    const shown = useMemo(() => asSeenOn(editor.complete, device), [editor.complete, device]);

    const changePicture = (slot: PictureSlot, value: BackgroundSlot | undefined) => {
        editor.change(`backgrounds.${slot}`, value);
        if (!PICTURE_PAGES[slot].includes(previewPage)) setPreviewPage(PICTURE_PAGES[slot][0]);
    };

    // Another device or menu size starts again from what that one normally does.
    const menuView = `${device}:${shown.style?.navigation?.size ?? ''}:${shown.style?.navigation?.autoHide ?? ''}:${shown.style?.navigation?.autoCollapse ?? ''}`;
    const canOpenMenu = menuCanOpen(shown) && pageHasMenu(previewPage, device);
    const isMenuOpen = canOpenMenu && (menuChoice?.view === menuView ? menuChoice.isOpen : menuStartsOpen(shown, device));
    const setMenuOpen = (isOpen: boolean) => setMenuChoice({ view: menuView, isOpen });

    const { width, height, maxScale } = DEVICES[device];

    return (
        <ManifestEditor
            editor={editor}
            title="Template"
            description="Every change shows in the preview at once. People see it after you save."
            sections={FIELD_SECTIONS}
            onFieldChanged={field => { if (field.path === 'style.surfaces.look') setPreviewPage('menus'); }}
            pictures={(
                <TemplatePictures
                    slots={PICTURE_SLOTS}
                    intro="Each one is shown behind the page on every device, never while something plays."
                    wideScreen="TV"
                    draft={editor.draft}
                    complete={editor.complete}
                    onUpload={editor.upload}
                    onChange={changePicture}
                />
            )}
            preview={(
                <>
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
                        <div className={!canOpenMenu ? 'invisible' : undefined}>
                            <TabStrip
                                size="sm"
                                className="flex-wrap"
                                active={isMenuOpen ? 'open' : 'folded'}
                                onChange={key => setMenuOpen(key === 'open')}
                                tabs={[{ key: 'folded', label: isHandheld(device) || menuHides(shown) ? 'Menu hidden' : 'Menu folded' }, { key: 'open', label: 'Menu open' }]}
                            />
                        </div>
                    </div>
                    <TemplatePreviewFrame manifest={shown} width={width} height={height} fills={device === 'web'} maxScale={maxScale}>
                        <TemplatePreviewScreen manifest={shown} page={previewPage} device={device} isMenuOpen={isMenuOpen} onToggleMenu={() => setMenuOpen(!isMenuOpen)} />
                    </TemplatePreviewFrame>
                    <p className="m-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>
                        Drawn with the web app&apos;s own parts and laid out as each app lays out its pages. Small details can still differ from the app.
                    </p>
                </>
            )}
        />
    );
}
