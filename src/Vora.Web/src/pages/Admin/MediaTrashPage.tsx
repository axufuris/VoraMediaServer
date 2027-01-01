import { useCallback, useEffect, useState } from 'react';
import { useParams } from 'react-router-dom';
import { mediaTrashService, type TrashMediaItem } from '../../api/Media/mediaTrashService';
import { thumbUrl } from '../../utils/thumbnails';
import { useDialog } from '../../dialogs';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import TrashRetentionSettings from '../../components/Admin/Settings/Server/TrashRetentionSettings';
import EmptyState from '../../components/Admin/Primitives/EmptyState';
import { episodeCode, seasonName } from '../../utils/seasonLabel';
import Button from '../../components/Client/Primitives/Button';
import { ROW_COLUMNS } from '../../components/Admin/Primitives/wideLayout';

const TYPE_LABELS: Record<string, string> = {
    Movie: 'Movie',
    TvShow: 'Show',
    Season: 'Season',
    Episode: 'Episode',
    Book: 'Book',
    ComicIssue: 'Comic',
};

function seasonEpisodeLabel(item: TrashMediaItem): string | null {
    if (item.type === 'Episode' && item.seasonNumber != null && item.episodeNumber != null) {
        return episodeCode(item.seasonNumber, item.episodeNumber, item.endEpisodeNumber);
    }
    if (item.type === 'Season' && item.seasonNumber != null) {
        return seasonName(item.seasonNumber);
    }
    return null;
}

function formatMissingSince(iso: string) {
    const then = new Date(iso).getTime();
    const days = Math.floor((Date.now() - then) / (1000 * 60 * 60 * 24));
    if (days <= 0) return 'today';
    if (days === 1) return '1 day ago';
    return `${days} days ago`;
}

export default function MediaTrashPage() {
    const dialog = useDialog();
    const { serverId } = useParams<{ serverId?: string }>();
    const [items, setItems] = useState<TrashMediaItem[]>([]);
    const [loading, setLoading] = useState(true);
    const [busyId, setBusyId] = useState<string | null>(null);

    const load = useCallback(async () => {
        setLoading(true);
        try {
            setItems(await mediaTrashService.getTrash(serverId));
        } catch (error) {
            console.error('Failed to load media trash', error);
        } finally {
            setLoading(false);
        }
    }, [serverId]);

    useEffect(() => { load(); }, [load]);

    const handleRestore = async (item: TrashMediaItem) => {
        setBusyId(item.id);
        try {
            await mediaTrashService.restore(item.id, serverId);
            setItems(prev => prev.filter(i => i.id !== item.id));
        } catch (error: unknown) {
            const err = error as { response?: { data?: { message?: string } } };
            await dialog.alert(err.response?.data?.message || 'Failed to restore item.');
        } finally {
            setBusyId(null);
        }
    };

    const handlePurge = async (item: TrashMediaItem) => {
        if (!await dialog.confirm(`Permanently delete "${item.title}" and its watch progress, ratings, and markers? This cannot be undone.`)) return;
        setBusyId(item.id);
        try {
            await mediaTrashService.purge(item.id, serverId);
            setItems(prev => prev.filter(i => i.id !== item.id));
        } catch (error: unknown) {
            const err = error as { response?: { data?: { message?: string } } };
            await dialog.alert(err.response?.data?.message || 'Failed to delete item.');
        } finally {
            setBusyId(null);
        }
    };

    return (
        <div data-vora-page="">
            <PageHeader
                title="Media Trash"
                description="Titles whose files have gone missing. Watch progress and ratings are kept, and a title comes back by itself when its file does."
            />

            <div className="px-8 max-md:px-4 pb-10 pt-6 space-y-6">
                {loading ? (
                    <div className="vora-skeleton h-48" />
                ) : items.length === 0 ? (
                    <div className="vora-card">
                        <EmptyState
                            title="Trash is empty"
                            description="No media is currently missing. When a file disappears, its item shows up here."
                            icon={<svg className="w-6 h-6" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={1.5} d="M5 13l4 4L19 7" /></svg>}
                        />
                    </div>
                ) : (
                    <div className={ROW_COLUMNS}>
                        {items.map(item => (
                            <div key={item.id} className="vora-card p-3 flex items-center gap-4 max-md:flex-wrap max-md:gap-3">
                                <div className="w-12 h-[72px] shrink-0 overflow-hidden rounded-sm" style={{ background: 'var(--vora-bg-sunken)' }}>
                                    {item.posterUrl && (
                                        <img src={thumbUrl(item.posterUrl, 200)} alt={item.title} loading="lazy" decoding="async" className="w-full h-full object-cover" />
                                    )}
                                </div>
                                <div className="min-w-0 flex-1">
                                    <div className="flex items-center gap-2">
                                        <span className="text-[11px] font-semibold px-2 py-0.5 rounded bg-[var(--vora-bg-sunken)] text-[var(--vora-text-secondary)]">{TYPE_LABELS[item.type] ?? item.type}</span>
                                        {seasonEpisodeLabel(item) && (
                                            <span className="text-[11px] font-mono font-semibold px-1.5 py-0.5 rounded bg-[var(--vora-bg-sunken)] text-[var(--vora-text-muted)] shrink-0">{seasonEpisodeLabel(item)}</span>
                                        )}
                                        <p className="font-medium text-[var(--vora-text-primary)] truncate">{item.title}</p>
                                    </div>
                                    <p className="text-xs text-[var(--vora-text-muted)] mt-1 truncate">
                                        {item.seriesTitle ? `${item.seriesTitle} · ` : ''}{item.libraryName ?? 'Unknown library'} · missing {formatMissingSince(item.missingSince)}
                                    </p>
                                </div>
                                <div className="flex gap-2 shrink-0 max-md:basis-full max-md:justify-end">
                                    <Button
                                        type="button"
                                        disabled={busyId === item.id}
                                        onClick={() => handleRestore(item)}
                                        size="xs"
                                    >
                                        Restore
                                    </Button>
                                    <Button
                                        type="button"
                                        disabled={busyId === item.id}
                                        onClick={() => handlePurge(item)}
                                        variant="danger-soft" size="xs"
                                    >
                                        Delete now
                                    </Button>
                                </div>
                            </div>
                        ))}
                    </div>
                )}

                <TrashRetentionSettings serverId={serverId} />
            </div>
        </div>
    );
}
