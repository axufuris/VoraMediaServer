import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { libraryService, type LibrarySummary } from '../../api/Media/libraryService';
import PageHeader from '../../components/Admin/Primitives/PageHeader';
import EntityCard from '../../components/Admin/Primitives/EntityCard';
import HealthBadge from '../../components/Admin/Primitives/HealthBadge';
import EmptyState from '../../components/Admin/Primitives/EmptyState';
import Button from '../../components/Client/Primitives/Button';
import { MORE_CARDS } from '../../components/Admin/Primitives/wideLayout';
import { LIBRARY_TYPE_LABELS } from '../../utils/libraryTypes';
import { useSignalREvent } from '../../hooks/useSignalREvent';

export default function LibraryDashboard() {
    const { serverId } = useParams<{ serverId?: string }>();
    const navigate = useNavigate();
    const [libraries, setLibraries] = useState<LibrarySummary[]>([]);
    const [loading, setLoading] = useState(true);

    const loadLibraries = useCallback(() => {
        libraryService.getLibraries(serverId)
            .then(setLibraries)
            .catch(console.error)
            .finally(() => setLoading(false));
    }, [serverId]);

    useEffect(loadLibraries, [loadLibraries]);
    useSignalREvent('LibrariesChanged', loadLibraries);

    return (
        <div data-vora-page="">
            <PageHeader
                title="Libraries"
                description="Your movies, shows, other videos, music and books, and the folders they come from."
                actions={
                    <Button variant="primary"
                        type="button"
                        onClick={() => navigate(serverId ? `/admin/server/${serverId}/libraries/new` : '/admin/libraries/new')}
                    >
                        <svg className="w-4 h-4" fill="none" stroke="currentColor" viewBox="0 0 24 24"><path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M12 6v6m0 0v6m0-6h6m-6 0H6" /></svg>
                        Add library
                    </Button>
                }
            />

            <div className="px-8 max-md:px-4 pt-6 pb-10">
                {loading ? (
                    <div className={`grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4 ${MORE_CARDS}`}>
                        {[1, 2, 3].map(i => <div key={i} className="vora-skeleton h-32" />)}
                    </div>
                ) : (
                    libraries.length === 0 ? (
                        <div className="vora-card">
                            <EmptyState
                                title="No libraries yet"
                                description="Add one to bring in your movies, shows or music."
                                actionLabel="Add library"
                                onAction={() => navigate(serverId ? `/admin/server/${serverId}/libraries/new` : '/admin/libraries/new')}
                            />
                        </div>
                    ) : (
                        <div className={`grid grid-cols-1 md:grid-cols-2 lg:grid-cols-3 gap-4 ${MORE_CARDS}`}>
                            {[...libraries].sort((a, b) => a.name.localeCompare(b.name)).map(lib => (
                                <EntityCard
                                    key={lib.id}
                                    title={lib.name}
                                    subtitle={LIBRARY_TYPE_LABELS[lib.type] ?? lib.type}
                                    badge={<HealthBadge tone={lib.isBeingWatched ? 'ok' : 'neutral'}>{lib.isBeingWatched ? 'Watching for new files' : 'Not watching'}</HealthBadge>}
                                    onClick={() => navigate(serverId ? `/admin/server/${serverId}/libraries/${lib.id}/manage` : `/admin/libraries/${lib.id}/manage`)}
                                    footer={
                                        <div className="text-xs font-semibold text-[var(--vora-accent-text)] text-right">
                                            Manage →
                                        </div>
                                    }
                                />
                            ))}
                        </div>
                    )
                )}
            </div>
        </div>
    );
}
