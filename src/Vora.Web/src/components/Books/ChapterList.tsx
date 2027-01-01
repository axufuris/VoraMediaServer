import { useEffect, useRef } from 'react';
import type { BookChapter } from '../../api/Books/bookService';
import { formatPlaybackTime } from '../../utils/playbackTime';
import MenuItem from '../Client/Primitives/MenuItem';

interface ChapterListProps {
    chapters: BookChapter[];
    currentIndex?: number;
    followCurrent?: boolean;
    onSelect: (chapter: BookChapter) => void;
}

export default function ChapterList({ chapters, currentIndex, followCurrent = false, onSelect }: ChapterListProps) {
    const currentRef = useRef<HTMLButtonElement>(null);

    useEffect(() => {
        if (followCurrent) currentRef.current?.scrollIntoView?.({ block: 'nearest' });
    }, [followCurrent, currentIndex]);

    return (
        <ol aria-label="Chapters" className="m-0 list-none space-y-1 p-0">
            {chapters.map(chapter => {
                const current = chapter.index === currentIndex;
                return (
                    <li key={chapter.index}>
                        <MenuItem
                            ref={current ? currentRef : undefined}
                            type="button"
                            tone={current ? 'accent' : 'default'}
                            aria-current={current ? 'true' : undefined}
                            onClick={() => onSelect(chapter)}
                            className="justify-between gap-4 rounded-md"
                        >
                            <span className="min-w-0 truncate" title={chapter.title}>{chapter.title}</span>
                            <span className="shrink-0 tabular-nums opacity-75">{formatPlaybackTime(chapter.endSeconds - chapter.startSeconds)}</span>
                        </MenuItem>
                    </li>
                );
            })}
        </ol>
    );
}
