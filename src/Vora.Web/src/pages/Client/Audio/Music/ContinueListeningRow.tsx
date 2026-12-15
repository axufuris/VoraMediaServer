import type { SmartListEntry } from '../../../../api/Collections/smartListService';
import MediaRow, { MediaRowItem } from '../../../../components/Client/Primitives/MediaRow';
import ContinueListeningTile from '../../../../components/Music/ContinueListeningTile';
import { continueListeningKey, type ResumeList } from '../../../../utils/musicResume';

interface ContinueListeningRowProps {
    entries: SmartListEntry[];
    serverId?: string;
    onOpenList: (kind: ResumeList, id: string) => void;
    onChanged: () => void;
}

// Where each music queue the profile left off stopped, and each podcast
// episode left part way, which plays on from its place: the row Home shows.
// A playlist, smart playlist, artist or mood opens on the song it stopped on,
// with a play button that continues it straight away; any other tile continues
// straight away. The close button takes a tile off the row.
export default function ContinueListeningRow({ entries, serverId, onOpenList, onChanged }: ContinueListeningRowProps) {
    if (entries.length === 0) return null;

    return (
        <MediaRow title="Continue Listening">
            {entries.map(entry => (
                <MediaRowItem key={continueListeningKey(entry)}>
                    <ContinueListeningTile entry={entry} serverId={serverId} onOpenList={onOpenList} onChanged={onChanged} />
                </MediaRowItem>
            ))}
        </MediaRow>
    );
}
