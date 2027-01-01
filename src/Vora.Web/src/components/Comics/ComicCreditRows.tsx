import { useNavigate } from 'react-router-dom';
import type { ComicPerson, ComicTopic, ComicTopicKind } from '../../api/Comics/comicService';
import { issueCount } from '../../utils/comicLabels';
import MediaCard from '../Client/Primitives/MediaCard';
import MediaRow, { MediaRowItem } from '../Client/Primitives/MediaRow';
import { creatorPath, topicPath } from './comicPaths';

interface ComicCreditRowsProps {
    topics: ComicTopic[];
    people: ComicPerson[];
    libraryId: string;
    serverId?: string;
    ofOneIssue?: boolean;
}

export default function ComicCreditRows({ topics, people, libraryId, serverId, ofOneIssue }: ComicCreditRowsProps) {
    const navigate = useNavigate();
    const topicRow = (title: string, kind: ComicTopicKind) => {
        const shown = topics.filter(topic => topic.kind === kind);
        return shown.length > 0 && (
            <MediaRow title={title} variant="section">
                {shown.map(topic => (
                    <MediaRowItem key={topic.id}>
                        <MediaCard
                            title={topic.name}
                            captionLines={ofOneIssue ? [] : [issueCount(topic.issues)]}
                            imageUrl={topic.imageUrl}
                            size="xs"
                            navId={topic.id}
                            onClick={() => { void navigate(topicPath(topic, libraryId, serverId)); }}
                        />
                    </MediaRowItem>
                ))}
            </MediaRow>
        );
    };
    return (
        <>
            {ofOneIssue && topicRow('Story arcs', 'StoryArc')}
            {topicRow('Characters', 'Character')}
            {people.length > 0 && (
                <MediaRow title="Creators" variant="section">
                    {people.map(person => (
                        <MediaRowItem key={person.id}>
                            <MediaCard
                                title={person.name}
                                captionLines={[person.roles.join(', ')]}
                                imageUrl={person.imageUrl}
                                shape="circle"
                                size="xs"
                                navId={person.id}
                                onClick={() => { void navigate(creatorPath(person, libraryId, serverId)); }}
                            />
                        </MediaRowItem>
                    ))}
                </MediaRow>
            )}
        </>
    );
}
