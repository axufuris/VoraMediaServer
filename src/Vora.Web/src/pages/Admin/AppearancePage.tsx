import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { themeService, type AdminThemeVM } from '../../api/System/themeService';
import { useDialog } from '../../dialogs';
import { useSignalREvent } from '../../hooks/useSignalREvent';
import { completeCustomTheme, DEFAULT_ADMIN_THEME, findBuiltInAdminTheme } from '../../theme/builtInAdminThemes';
import { useTheme } from '../../theme/useTheme';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import EmptyState from '../../components/Admin/Primitives/EmptyState';
import ImportButton from '../../components/Admin/Templates/ImportButton';
import ManifestCard, { type ManifestCardAction } from '../../components/Admin/Templates/ManifestCard';
import { useBusyAction } from '../../components/Admin/Templates/useBusyAction';
import { saveFile } from '../../components/Admin/Integrations/integrations';
import { resolveAdminPath } from '../../components/Admin/Shell/adminNavData';
import Button from '../../components/Client/Primitives/Button';
import { MORE_CARDS } from '../../components/Admin/Primitives/wideLayout';

const GRID = `grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3 ${MORE_CARDS}`;

export default function AppearancePage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const dialog = useDialog();
    const navigate = useNavigate();
    const { setActive } = useTheme();
    const { isBusy, run } = useBusyAction();
    const [themes, setThemes] = useState<AdminThemeVM[]>([]);
    const [defaultId, setDefaultId] = useState<string | null>(null);
    const [isLoading, setIsLoading] = useState(true);

    const load = useCallback(async () => {
        try {
            const [list, active] = await Promise.all([themeService.getAll(serverId), themeService.getActive(serverId)]);
            setThemes(list);
            setDefaultId(active.themeId);
        } catch (err) {
            console.error('Failed to load the admin themes', err);
        } finally {
            setIsLoading(false);
        }
    }, [serverId]);

    useEffect(() => { void load(); }, [load]);
    useSignalREvent<string>('AdminThemeChanged', useCallback(() => { void load(); }, [load]));

    const openEditor = (id: string) => navigate(resolveAdminPath(`/admin/appearance/${encodeURIComponent(id)}`, serverId));

    const setDefault = ({ theme }: AdminThemeVM) => run('Could not set the default', async () => {
        if (await setActive(theme.id, theme.revision)) setDefaultId(theme.id);
        else await dialog.alert({ title: 'Could not set the default', message: 'Please try again.', tone: 'danger' });
    });

    const copy = async (item?: AdminThemeVM) => {
        const name = await dialog.prompt({
            title: item ? `Copy ${item.theme.name}` : 'New theme',
            message: item ? 'Name the copy.' : `Name the theme. It starts out looking like ${DEFAULT_ADMIN_THEME.name}.`,
            defaultValue: item ? `${item.theme.name} copy` : '',
            placeholder: 'Midnight',
            confirmText: 'Create',
        });
        if (!name?.trim()) return;
        await run('Could not create the theme', async () => {
            const created = item && !item.theme.isBuiltIn
                ? await themeService.copy(item.theme.id, name.trim(), serverId)
                : await themeService.create({
                    name: name.trim(),
                    version: '1.0.0',
                    extends: item?.theme.id ?? DEFAULT_ADMIN_THEME.id,
                    tokens: { colors: {} },
                }, serverId);
            openEditor(created.theme.id);
        });
    };

    const exportTheme = ({ theme }: AdminThemeVM) => run('Could not export the theme', async () => {
        saveFile(await themeService.exportTheme(theme.id, serverId), `${theme.id}.zip`);
    });

    const importTheme = (file: File) => run('Could not import the theme', async () => {
        const imported = await themeService.importTheme(file, serverId);
        await load();
        await dialog.alert({ title: `${imported.theme.name} imported`, message: 'Set it as the default to use it.', tone: 'success' });
    });

    const remove = async ({ theme }: AdminThemeVM) => {
        const ok = await dialog.confirm({
            title: `Delete ${theme.name}?`,
            message: theme.id === defaultId
                ? `Its pictures are deleted too, and the server admin goes back to ${DEFAULT_ADMIN_THEME.name}.`
                : 'Its pictures are deleted too.',
            confirmText: 'Delete',
            tone: 'danger',
        });
        if (ok) await run('Could not delete the theme', async () => {
            await themeService.remove(theme.id, serverId);
            await load();
        });
    };

    const actionsFor = (item: AdminThemeVM): ManifestCardAction[] => [
        ...(item.canEdit ? [{ label: 'Edit', onClick: () => openEditor(item.theme.id) }] : []),
        { label: 'Copy', onClick: () => void copy(item) },
        ...(item.theme.isBuiltIn ? [] : [{ label: 'Export', onClick: () => void exportTheme(item) }]),
        ...(item.canEdit ? [{ label: 'Delete', onClick: () => void remove(item), isDanger: true }] : []),
    ];

    return (
        <div data-vora-page="" className="min-h-full pb-16">
            <PageHeader
                title="Admin Themes"
                description="Make themes for the server admin and pick the one it uses."
                actions={(
                    <>
                        <ImportButton label="Theme file to import" disabled={isBusy} onPick={file => void importTheme(file)} />
                        <Button type="button" onClick={() => void copy()} disabled={isBusy} variant="primary">New theme</Button>
                    </>
                )}
            />

            <div className="px-8 pt-6 max-md:px-4">
                <p className="m-0 mb-4 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                    The default is what every admin of this server sees. It doesn&apos;t change what people see when they watch; client templates do that.
                </p>
                {isLoading ? (
                    <div className={GRID}>{[1, 2, 3].map(i => <div key={i} className="vora-skeleton h-56" />)}</div>
                ) : themes.length === 0 ? (
                    <div className="vora-card">
                        <EmptyState title="The themes could not be loaded" description="Check that the server is running, then try again." actionLabel="Try again" onAction={() => void load()} />
                    </div>
                ) : (
                    <div className={GRID}>
                        {themes.map(item => (
                            <ManifestCard
                                key={item.theme.id}
                                template={item.theme}
                                colors={item.manifest ? completeCustomTheme(item.manifest, '') : findBuiltInAdminTheme(item.theme.id)}
                                drawing="admin"
                                warnings={item.warnings}
                                actions={actionsFor(item)}
                                isDefault={item.theme.id === defaultId}
                                defaultLabel="In use"
                                isBusy={isBusy}
                                onSetDefault={() => void setDefault(item)}
                            />
                        ))}
                    </div>
                )}
            </div>
        </div>
    );
}
