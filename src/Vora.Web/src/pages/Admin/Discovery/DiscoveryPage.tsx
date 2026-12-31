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

export default function DiscoveryPage() {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const [configs, setConfigs] = useState<DiscoveryRowConfig[]>([]);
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

    const moveRow = (from: number, to: number) => {
        const _configs = [...configs];
        const draggedItemContent = _configs.splice(from, 1)[0];
        _configs.splice(to, 0, draggedItemContent);
        setConfigs(_configs);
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

    const toggleEnabled = (index: number) => {
        const newConfigs = [...configs];
        newConfigs[index].isEnabled = !newConfigs[index].isEnabled;
        setConfigs(newConfigs);
    };

    const handleSave = async () => {
        setIsSaving(true);
        try {
            await discoveryService.updateAdminConfigs(configs, serverId);
            await dialog.alert('Discovery layout saved.');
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
                description="Curate the dynamic rows that appear on the client Discover page."
            />

            <div className="px-8 max-md:px-4 pt-6 pb-10 max-w-6xl mx-auto">
                <FeatureToggle
                    featureKey="discover"
                    label="Enable Discover"
                    description="When off, the Discover nav entry is hidden from clients and all Discover endpoints return 403. Existing settings below stay editable so you can configure ahead of time."
                    unavailableHint="No discovery provider configured — this stays hidden for clients until a TMDB or MyAnimeList API key is entered in Plugins."
                    serverId={serverId}
                />

                <section>
                        <p className="text-sm text-[var(--vora-text-muted)] mb-4">
                            Drag rows to reorder. Toggle to show or hide each row on the client Discover page.
                        </p>

                        {isLoading ? (
                            <div className="space-y-3">
                                {[1, 2, 3].map(i => <div key={i} className="vora-skeleton h-16" />)}
                            </div>
                        ) : configs.length === 0 ? (
                            <div className="vora-card">
                                <EmptyState
                                    title="No discovery rows available"
                                    description="Make sure a Discovery or Theater plugin is installed and enabled."
                                />
                            </div>
                        ) : (
                            <>
                                <div {...reorderListProps} className="space-y-2 mb-4">
                                    {configs.map((config, index) => (
                                        <div
                                            key={config.id}
                                            {...reorderRowProps(index)}
                                            style={touch.rowStyle(index)}
                                            draggable
                                            onDragStart={() => (dragItem.current = index)}
                                            onDragEnter={() => (dragOverItem.current = index)}
                                            onDragEnd={handleSort}
                                            onDragOver={(e) => e.preventDefault()}
                                            className={`flex items-center justify-between p-4 vora-card vora-card-interactive cursor-move ${config.isEnabled ? '' : 'opacity-60'}`}
                                        >
                                            <div className="flex items-center gap-3 min-w-0">
                                                <span {...touch.handleProps(index)} aria-hidden="true" className="flex shrink-0 touch-none p-1 -m-1">
                                                    <svg className="w-4 h-4 text-[var(--vora-text-disabled)] shrink-0" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M4 8h16M4 16h16" /></svg>
                                                </span>
                                                <div className="min-w-0">
                                                    <h3 className="text-sm font-semibold text-[var(--vora-text-primary)] truncate">{config.name}</h3>
                                                    <p className="text-xs text-[var(--vora-text-muted)] truncate">Provider: {config.providerName || config.providerId}</p>
                                                </div>
                                            </div>

                                            <Switch checked={config.isEnabled} onChange={() => toggleEnabled(index)} aria-label={`Show ${config.name}`} />
                                        </div>
                                    ))}
                                </div>

                                <Button
                                    type="button"
                                    onClick={handleSave}
                                    disabled={isSaving}
                                    variant="primary"
                                >
                                    {isSaving ? 'Saving…' : 'Save layout'}
                                </Button>
                            </>
                        )}
                    </section>
            </div>
        </div>
    );
}
