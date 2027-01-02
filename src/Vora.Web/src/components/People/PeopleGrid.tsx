import { useNavigate } from 'react-router-dom';
import type { VideoPerson } from '../../api/Media/videoPeopleService';
import { useCardsInSteps } from '../../hooks/useCardsInSteps';
import { isServerAdmin } from '../../utils/isServerAdmin';
import EmptyState from '../Client/Primitives/EmptyState';
import MediaGrid from '../Client/Primitives/MediaGrid';
import PersonCard from '../Client/Primitives/PersonCard';
import { personPath, videoCountLabel } from './people';
import { usePersonActions } from './usePersonActions';

export default function PeopleGrid({ people, serverId, onChanged }: { people: VideoPerson[]; serverId?: string; onChanged: () => void }) {
    const navigate = useNavigate();
    const actions = usePersonActions({ serverId, onChanged });
    const openMenu = actions.openMenu;
    const drawn = useCardsInSteps(people.length, 80);

    return (
        <>
            {people.length === 0 ? (
                <EmptyState
                    title="Nobody is tagged yet"
                    description={isServerAdmin()
                        ? 'Open a video and choose Add people, or use Select in the library to tag many videos at once.'
                        : 'People appear here once your server admin tags them in videos.'}
                />
            ) : (
                <MediaGrid>
                    {people.slice(0, drawn).map(person => (
                        <PersonCard
                            key={person.id}
                            name={person.name}
                            characterName={videoCountLabel(person.videoCount)}
                            imageUrl={person.photoUrl}
                            navId={`person|${person.id}`}
                            fill
                            onClick={() => navigate(personPath(person.id, serverId))}
                            onMenu={openMenu && (at => openMenu(person, at))}
                        />
                    ))}
                </MediaGrid>
            )}
            {actions.overlays}
        </>
    );
}
