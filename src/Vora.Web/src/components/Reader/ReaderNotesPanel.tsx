import type { Annotation } from '../../api/Books/annotationService';
import type { ContentsEntry } from '../../reader/bookMap';
import { markColorOn, type MarkColor } from '../../reader/markColors';
import type { ReadingLocator } from '../../reader/readingTypes';
import Button from '../Client/Primitives/Button';
import MenuItem from '../Client/Primitives/MenuItem';
import MarkColorPicker from './MarkColorPicker';
import { chapterOf, type PlacedNote } from './readerNotes';
import ReaderPanel from './ReaderPanel';

interface ReaderNotesPanelProps {
    notes: PlacedNote[];
    unplaced: string[];
    contents: ContentsEntry[];
    background: string;
    canHighlight?: boolean;
    onPick: (place: ReadingLocator) => void;
    onAddNote: () => void;
    onSave: () => void;
    onEdit: (note: Annotation) => void;
    onColor: (note: Annotation, color: MarkColor) => void;
    onRemove: (note: Annotation) => void;
    onClose: () => void;
}

const KINDS: Record<Annotation['kind'], string> = { Bookmark: 'Bookmark', Highlight: 'Highlight', Note: 'Note' };

export default function ReaderNotesPanel({ notes, unplaced, contents, background, canHighlight = true, onPick, onAddNote, onSave, onEdit, onColor, onRemove, onClose }: ReaderNotesPanelProps) {
    return (
        <ReaderPanel title="Notes and bookmarks" onClose={onClose}>
            <div className="flex flex-wrap gap-2 px-5 pb-3">
                <Button type="button" size="sm" onClick={onAddNote}>Add a note to this page</Button>
                {notes.length > 0 && <Button type="button" variant="ghost" size="sm" title="Save all notes and highlights as a Markdown file" onClick={onSave}>Save as file</Button>}
            </div>
            {notes.length === 0 && <p className="px-5 pb-5 text-sm text-[var(--vora-text-muted)]">{canHighlight && 'Select text to highlight it or add a note. '}Bookmark a page with the ribbon at the top.</p>}
            <ul aria-label="Notes and bookmarks" className="m-0 list-none overflow-y-auto p-0 pb-3">
                {notes.map(({ note, place }) => {
                    const chapter = chapterOf(place, contents);
                    const progress = place.locations.totalProgression;
                    const where = [KINDS[note.kind], chapter, progress === undefined ? undefined : `${Math.round(progress * 100)}%`].filter(Boolean).join(' · ');
                    return (
                        <li key={note.id} className="border-t border-[var(--vora-border-subtle)] py-2">
                            <MenuItem type="button" onClick={() => onPick(place)}>
                                <span className="flex min-w-0 flex-col gap-1 whitespace-normal text-left">
                                    <span className="text-xs opacity-75">{where}</span>
                                    {note.quotedText && (
                                        <span className="line-clamp-4 border-l-4 pl-2" style={{ borderColor: markColorOn(note.color ?? 'Yellow', background) }}>{note.quotedText}</span>
                                    )}
                                    {note.note && <span className="whitespace-pre-wrap font-medium">{note.note}</span>}
                                </span>
                            </MenuItem>
                            {unplaced.includes(note.id) && <p className="px-4 pb-1 text-xs text-[var(--vora-warning-text)]">Couldn&apos;t find this passage in the book&apos;s current file.</p>}
                            <div className="flex flex-wrap items-center gap-1 px-3">
                                {note.quotedText && <MarkColorPicker background={background} current={note.color ?? 'Yellow'} labelFor={color => `Change to ${color.toLowerCase()}`} onPick={color => onColor(note, color)} />}
                                <Button type="button" variant="ghost" size="xs" onClick={() => onEdit(note)}>{note.note ? 'Edit note' : 'Add note'}</Button>
                                <Button type="button" variant="ghost" size="xs" aria-label={`Delete this ${KINDS[note.kind].toLowerCase()}`} onClick={() => onRemove(note)}>Delete</Button>
                            </div>
                        </li>
                    );
                })}
            </ul>
        </ReaderPanel>
    );
}
