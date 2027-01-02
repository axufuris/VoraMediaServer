import { useState } from 'react';
import { useNavigate } from 'react-router-dom';
import { videoPeopleService, type TaggedPerson } from '../../api/Media/videoPeopleService';
import { useDialog } from '../../dialogs';
import { errorDetail } from '../../utils/apiError';
import { isServerAdmin } from '../../utils/isServerAdmin';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import PersonCard from '../Client/Primitives/PersonCard';
import PeoplePickerModal from './PeoplePickerModal';
import { personPath } from './people';
import { usePersonActions } from './usePersonActions';

interface PeopleRowProps {
    videoId: string;
    people: TaggedPerson[];
    serverId?: string;
    onChanged: () => void;
}

export default function PeopleRow({ videoId, people, serverId, onChanged }: PeopleRowProps) {
    const navigate = useNavigate();
    const dialog = useDialog();
    const [picking, setPicking] = useState(false);

    const removeFromVideo = async (person: TaggedPerson) => {
        try {
            await videoPeopleService.changePeople({ mediaItemIds: [videoId], addPersonIds: [], removePersonIds: [person.id] }, serverId);
            onChanged();
        } catch (error) {
            await dialog.alert(errorDetail(error, "Couldn't change the people"));
        }
    };

    const actions = usePersonActions({ serverId, videoId, onChanged, onRemoveFromVideo: person => { void removeFromVideo(person); } });
    const openMenu = actions.openMenu;
    if (people.length === 0 && !isServerAdmin()) return null;

    return (
        <>
            <MediaRow title="People" variant="section">
                {people.map(person => (
                    <MediaRowItem key={person.id}>
                        <PersonCard
                            name={person.name}
                            imageUrl={person.photoUrl}
                            size="sm"
                            navId={`person|${person.id}`}
                            onClick={() => navigate(personPath(person.id, serverId))}
                            onMenu={openMenu && (at => openMenu(person, at))}
                        />
                    </MediaRowItem>
                ))}
                {isServerAdmin() && (
                    <MediaRowItem key="add">
                        <PersonCard name="Add people" isAddTile size="sm" navId="person|add" onClick={() => setPicking(true)} />
                    </MediaRowItem>
                )}
            </MediaRow>
            {picking && <PeoplePickerModal purpose="set" videoIds={[videoId]} inVideo={people} serverId={serverId} onClose={() => setPicking(false)} onSaved={onChanged} />}
            {actions.overlays}
        </>
    );
}
