import { useCallback, useEffect, useMemo, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { themeService, type AdminThemeVM } from '../../api/System/themeService';
import { completeCustomTheme } from '../../theme/builtInAdminThemes';
import type { PartialThemeManifest } from '../../theme/types';
import EmptyState from '../../components/Admin/Primitives/EmptyState';
import { resolveAdminPath } from '../../components/Admin/Shell/adminNavData';
import { TabStrip } from '../../components/Client/Primitives/Tabs';
import ManifestEditor from '../../components/Admin/Templates/ManifestEditor';
import TemplatePictures from '../../components/Admin/Templates/TemplatePictures';
import TemplatePreviewFrame from '../../components/Admin/Templates/TemplatePreviewFrame';
import ThemePreviewScreen, { type ThemePreviewPage } from '../../components/Admin/Templates/ThemePreviewScreen';
import { THEME_PICTURE_SLOTS, THEME_SECTIONS } from '../../components/Admin/Templates/themeFields';
import type { TemplateField } from '../../components/Admin/Templates/templateFields';
import { useManifestDraft, type ManifestStore, type SavedManifest } from '../../components/Admin/Templates/useManifestDraft';

type Screen = 'computer' | 'phone';

const SCREENS: Record<Screen, { width: number; height: number }> = {
    computer: { width: 1280, height: 860 },
    phone: { width: 390, height: 844 },
};
const SCREEN_TABS: { key: Screen; label: string }[] = [{ key: 'computer', label: 'Computer' }, { key: 'phone', label: 'Phone' }];
const PAGE_TABS: { key: ThemePreviewPage; label: string }[] = [
    { key: 'dashboard', label: 'Dashboard' },
    { key: 'settings', label: 'Settings' },
    { key: 'dialogs', label: 'Menus and messages' },
];

/** The preview page that shows what a setting changes, where the open one may not. */
function pageFor({ path }: TemplateField): ThemePreviewPage | null {
    if (path.startsWith('style.tabs.') || path.startsWith('style.fields.')) return 'settings';
    return path === 'style.surfaces.look' || path === 'tokens.radii.xl' ? 'dialogs' : null;
}

const toSaved = ({ manifest, theme }: AdminThemeVM): SavedManifest => ({ manifest, revision: theme.revision });

export default function AdminThemeEditorPage() {
    const { serverId, themeId = '' } = useParams<{ serverId?: string; themeId: string }>();
    const [item, setItem] = useState<AdminThemeVM | null>(null);
    const [isMissing, setIsMissing] = useState(false);
    const navigate = useNavigate();
    const backToList = useCallback(() => navigate(resolveAdminPath('/admin/appearance', serverId)), [navigate, serverId]);

    useEffect(() => {
        themeService.get(themeId, serverId).then(setItem, (err: unknown) => {
            console.error('Failed to load the theme', err);
            setIsMissing(true);
        });
    }, [themeId, serverId]);

    if (isMissing || (item && (!item.canEdit || !item.manifest))) {
        return (
            <EmptyState
                title={isMissing ? 'This theme could not be opened' : 'This theme cannot be changed'}
                description={isMissing ? 'It may have been deleted.' : 'Copy it and change the copy.'}
                actionLabel="Back to themes"
                onAction={backToList}
            />
        );
    }
    if (!item?.manifest) return <div className="vora-skeleton m-8 h-96" />;
    return <ThemeEditor key={item.theme.id} manifest={item.manifest} revision={item.theme.revision} serverId={serverId} onBack={backToList} />;
}

function ThemeEditor({ manifest, revision, serverId, onBack }: {
    manifest: PartialThemeManifest;
    revision: string | null | undefined;
    serverId?: string;
    onBack: () => void;
}) {
    const store = useMemo<ManifestStore>(() => ({
        check: draft => themeService.check(draft, serverId),
        load: async id => toSaved(await themeService.get(id, serverId)),
        update: async (id, draft, opened) => toSaved(await themeService.update(id, draft, opened, serverId)),
        addPicture: (id, file) => themeService.addPicture(id, file, serverId),
        complete: draft => completeCustomTheme(draft, themeService.assetsBaseUrl(draft.id, serverId)),
    }), [serverId]);
    const editor = useManifestDraft({ noun: 'theme', manifest, revision, store, onBack });
    const [screen, setScreen] = useState<Screen>('computer');
    const [page, setPage] = useState<ThemePreviewPage>('dashboard');

    return (
        <ManifestEditor
            editor={editor}
            title="Theme"
            description="Every change shows in the preview at once. The server admin only changes after you save, and only while this theme is the default."
            sections={THEME_SECTIONS}
            onFieldChanged={field => setPage(current => pageFor(field) ?? current)}
            pictures={(
                <TemplatePictures
                    slots={THEME_PICTURE_SLOTS}
                    intro="Pictures sit behind the server admin."
                    wideScreen="computer"
                    draft={editor.draft}
                    complete={editor.complete}
                    onUpload={editor.upload}
                    onChange={(slot, value) => editor.change(`backgrounds.${slot}`, value)}
                />
            )}
            preview={(
                <>
                    <div className="mb-3 flex flex-wrap items-center justify-between gap-3">
                        <TabStrip size="sm" className="flex-wrap" active={screen} onChange={setScreen} tabs={SCREEN_TABS} />
                        <TabStrip size="sm" className="flex-wrap" active={page} onChange={setPage} tabs={PAGE_TABS} />
                    </div>
                    <TemplatePreviewFrame manifest={editor.complete} {...SCREENS[screen]} fills={screen === 'computer'}>
                        <ThemePreviewScreen page={page} />
                    </TemplatePreviewFrame>
                    <p className="m-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>A sample with made-up numbers, drawn with the server admin&apos;s own parts.</p>
                </>
            )}
        />
    );
}
