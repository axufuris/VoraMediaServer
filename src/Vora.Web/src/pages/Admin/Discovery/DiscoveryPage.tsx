import { useEffect, useState, useRef } from 'react';
import { useParams } from 'react-router-dom';
import { discoveryService, type DiscoveryRowConfig } from '../../../api/Discovery/discoveryService';
import { useDialog } from '../../../dialogs';
import FeatureToggle from '../../../components/Admin/Features/FeatureToggle';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import EmptyState from '../../../components/Admin/Primitives/EmptyState';
import { reorderListProps, reorderRowProps, useTouchReorder } from '../../../hooks/useTouchReorder';
import Button from '../../../components/Client/Primitives/Button';
import Switch from '../../../components/Client/Primitives/Switch';
import { TabStrip } from '../../../components/Client/Primitives/Tabs';
import { READING_TYPES, SECTION_NAMES, sectionOf, type DiscoverSection } from '../../../utils/readingType';

const SECTIONS: DiscoverSection[] = ['Screen', ...READING_TYPES];

export default function DiscoveryPage() {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const [configs, setConfigs] = useState<DiscoveryRowConfig[]>([]);
    const [picked, setPicked] = useState<DiscoverSection>('Screen');
    const [isLoading, setIsLoading] = useState(true);
    const [isSaving, setIsSaving] = useState(false);

    const dragItem = useRef<number | null>(null);
    const dragOverItem = useRef<number | null>(null);

    useEffect(() => {
        const loadConfigs = async () => {
            try {
                const data = await discoveryService.getAdminConfigs(serverId);
                setConfigs(data);
            } catch (error) {
                console.error('Failed to load discovery configs', error);
            } finally {
                setIsLoading(false);
            }
        };
        loadConfigs();
    }, [serverId]);

    const sections = SECTIONS.filter(known => configs.some(row => sectionOf(row) === known));
    const section = sections.find(known => known === picked) ?? sections[0] ?? 'Screen';
    const sectionRows = configs.filter(row => sectionOf(row) === section);

    const moveRow = (from: number, to: number) => {
        const ordered = [...sectionRows];
        const [dragged] = ordered.splice(from, 1);
        ordered.splice(to, 0, dragged);
        setConfigs(configs.map(row => (sectionOf(row) === section ? ordered.shift() ?? row : row)));
    };

    const touch = useTouchReorder(moveRow);

    const handleSort = () => {
        if (dragItem.current === null || dragOverItem.current === null) return;
        const from = dragItem.current;
        const to = dragOverItem.current;
        dragItem.current = null;
        dragOverItem.current = null;
        moveRow(from, to);
    };

    const toggleEnabled = (toggled: DiscoveryRowConfig) =>
        setConfigs(configs.map(row => (row === toggled ? { ...row, isEnabled: !row.isEnabled } : row)));

    const handleSave = async () => {
        setIsSaving(true);
        try {
            await discoveryService.updateAdminConfigs(configs, serverId);
            await dialog.alert('Saved.');
        } catch {
            await dialog.alert('Failed to save layout.');
        } finally {
            setIsSaving(false);
        }
    };

    return (
        <div data-vora-page="">
            <PageHeader
                title="Discover"
                description="What people see on the Discover page, where they find new things to watch and ask for."
            />

            <div className="px-8 max-md:px-4 pt-6 pb-10">
                <FeatureToggle
                    featureKey="discover"
                    label="Enable Discover"
                    description="Shows people new and popular titles that may not be in your library. When it is off, Discover is gone from every app. You can still set up the rows below."
                    unavailableHint="People do not see it yet: add a TMDB or MyAnimeList API key under Plugins, or a book, audiobook or comic library."
                    serverId={serverId}
                />

                <section>
                        <p className="text-sm text-[var(--vora-text-muted)] mb-4">
                            Drag the rows into the order you want, and switch off the ones you do not.
                        </p>

                        {isLoading ? (
                            <div className="space-y-3">
                                {[1, 2, 3].map(i => <div key={i} className="vora-skeleton h-16" />)}
                            </div>
                        ) : configs.length === 0 ? (
                            <div className="vora-card">
                                <EmptyState
                                    title="No rows yet"
                                    description="Add a TMDB or MyAnimeList key, or turn on In theaters, under Plugins. Rows for books and comics appear once you have a library for them."
                                />
                            </div>
                        ) : (
                            <>
                                {sections.length > 1 && (
                                    <TabStrip className="mb-4" tabs={sections.map(key => ({ key, label: SECTION_NAMES[key] }))} active={section} onChange={setPicked} />
                                )}
                                <div {...reorderListProps} className="mb-2 columns-[36rem] gap-3">
                                    {sectionRows.map((config, index) => (
                                        <div
                                            key={config.id}
                                            {...reorderRowProps(index)}
                                            style={touch.rowStyle(index)}
                                            draggable
                                            onDragStart={() => (dragItem.current = index)}
                                            onDragEnter={() => (dragOverItem.current = index)}
                                            onDragEnd={handleSort}
                                            onDragOver={(e) => e.preventDefault()}
                                            className={`mb-2 flex break-inside-avoid items-center justify-between p-4 vora-card vora-card-interactive cursor-move ${config.isEnabled ? '' : 'opacity-60'}`}
                                        >
                                            <div className="flex items-center gap-3 min-w-0">
                                                <span {...touch.handleProps(index)} aria-hidden="true" className="flex shrink-0 touch-none p-1 -m-1">
                                                    <svg className="w-4 h-4 text-[var(--vora-text-disabled)] shrink-0" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M4 8h16M4 16h16" /></svg>
                                                </span>
                                                <div className="min-w-0">
                                                    <h3 className="text-sm font-semibold text-[var(--vora-text-primary)] truncate">{config.name}</h3>
                                                    <p className="text-xs text-[var(--vora-text-muted)] truncate">From {config.providerName || config.providerId}</p>
                                                </div>
                                            </div>

                                            <Switch checked={config.isEnabled} onChange={() => toggleEnabled(config)} aria-label={`Show ${config.name}`} />
                                        </div>
                                    ))}
                                </div>

                                <Button
                                    type="button"
                                    onClick={handleSave}
                                    disabled={isSaving}
                                    variant="primary"
                                >
                                    {isSaving ? 'Saving…' : 'Save changes'}
                                </Button>
                            </>
                        )}
                    </section>
            </div>
        </div>
    );
}
