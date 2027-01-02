import { useCallback, useEffect, useState } from 'react';
import { useNavigate, useParams } from 'react-router-dom';
import { videoPeopleService, type VideoPersonDetails } from '../../../api/Media/videoPeopleService';
import ActorProfile from '../../../components/Client/Primitives/ActorProfile';
import Button from '../../../components/Client/Primitives/Button';
import EmptyState from '../../../components/Client/Primitives/EmptyState';
import type { MenuEntry } from '../../../components/Client/Primitives/menuEntries';
import { mediaMenuTarget } from '../../../components/Media/ItemMenu/mediaItemMenu';
import { usePersonActions } from '../../../components/People/usePersonActions';
import { videoCountLabel } from '../../../components/People/people';
import { useSignalREvent } from '../../../hooks/useSignalREvent';
import { errorDetail, isMissingOrForbidden } from '../../../utils/apiError';
import { mediaPath } from '../../../utils/mediaPath';
import { formatDate, yearOf } from '../../../utils/serverTime';

interface Opened {
    key: string;
    person?: VideoPersonDetails;
    failure?: string;
}

export default function VideoPersonPage() {
    const { serverId, id } = useParams<{ serverId?: string; id: string }>();
    const navigate = useNavigate();
    const key = `${serverId ?? ''}|${id ?? ''}`;
    const [opened, setOpened] = useState<Opened | null>(null);
    const [version, setVersion] = useState(0);
    const reload = useCallback(() => setVersion(known => known + 1), []);

    useEffect(() => {
        if (!id) return;
        let current = true;
        videoPeopleService.getPerson(id, serverId)
            .then(person => { if (current) setOpened({ key, person }); })
            .catch(error => {
                if (!current) return;
                const failure = isMissingOrForbidden(error) ? undefined : errorDetail(error, "The server couldn't load this person");
                setOpened(known => failure && known?.key === key && known.person ? known : { key, failure });
            });
        return () => { current = false; };
    }, [id, serverId, key, version]);

    useSignalREvent('VideoPeopleChanged', reload);

    const actions = usePersonActions({ serverId, onChanged: reload, onDeleted: () => navigate(-1) });
    const shown = opened?.key === key ? opened : null;

    if (!shown) return <div className="vora-skeleton h-[70vh] min-h-[540px]" />;
    if (!shown.person) {
        return shown.failure
            ? <EmptyState title="Couldn't load this person" description={shown.failure} />
            : <EmptyState title="Person not found" description="This person was removed, or none of their videos are shared with you." />;
    }

    const { person } = shown;
    const buttons = actions.entriesFor(person).filter((entry): entry is Extract<MenuEntry, { kind: 'action' }> => entry.kind === 'action');

    return (
        <>
            <ActorProfile
                name={person.name}
                role={videoCountLabel(person.videos.length)}
                profileImageUrl={person.photoUrl}
                biography={person.note}
                noBiography={null}
                isSquarePhoto
                birthday={person.birthday}
                creditsTitle="Videos"
                creditsSubtitle="Newest first"
                emptyTitle="No videos yet"
                emptyDescription={`Open a video and choose Add people to tag ${person.name} in it.`}
                notice={buttons.length > 0 && (
                    <div className="mt-6 flex flex-wrap gap-2">
                        {buttons.map(entry => <Button key={entry.key} type="button" size="sm" variant={entry.tone === 'danger' ? 'danger-soft' : 'secondary'} onClick={entry.onSelect}>{entry.label}</Button>)}
                    </div>
                )}
                onServer={person.videos.map(video => ({
                    key: video.id,
                    title: video.title,
                    posterUrl: video.posterUrl,
                    caption: formatDate(video.releaseDate, { dateStyle: 'medium' }) || null,
                    releaseDate: video.releaseDate,
                    year: yearOf(video.releaseDate),
                    onOpen: () => navigate(mediaPath(video, serverId)),
                    menu: mediaMenuTarget(video, serverId, { onChanged: reload, onDeleted: reload }) ?? undefined,
                }))}
                knownFor={[]}
            />
            {actions.overlays}
        </>
    );
}
