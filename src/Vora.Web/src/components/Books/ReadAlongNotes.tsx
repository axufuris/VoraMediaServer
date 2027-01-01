import type { BookDetails } from '../../api/Books/bookService';
import { readAlongService } from '../../api/Books/readAlongService';
import { useDialog } from '../../dialogs';
import { errorDetail } from '../../utils/apiError';
import { isEbook } from '../../utils/bookProgress';
import Button from '../Client/Primitives/Button';
import SectionHeader from '../Client/Primitives/SectionHeader';
import { readAlongText } from './readAlongText';

const CAN_START = ['NotMade', 'NoMatch', 'Failed'];

interface ReadAlongNotesProps {
    book: BookDetails;
    serverId?: string;
    onChanged: () => void;
}

export default function ReadAlongNotes({ book, serverId, onChanged }: ReadAlongNotesProps) {
    const dialog = useDialog();
    const notes = book.otherEditions.flatMap(edition => {
        const text = edition.readAlong && readAlongText(edition.readAlong);
        return edition.readAlong && text ? [{ edition, state: edition.readAlong, text }] : [];
    });
    if (notes.length === 0) return null;

    const make = async (otherId: string) => {
        const [ebookId, audiobookId] = isEbook(book) ? [book.id, otherId] : [otherId, book.id];
        try {
            await readAlongService.make(ebookId, audiobookId, serverId);
            onChanged();
        } catch (error) {
            await dialog.alert({ title: "Couldn't start read-along", message: errorDetail(error, 'Try again in a moment.'), tone: 'danger' });
        }
    };

    return (
        <section>
            <SectionHeader title="Read-along" underline />
            <ul className="m-0 mt-3 list-none space-y-3 p-0">
                {notes.map(({ edition, state, text }) => (
                    <li key={edition.id} className="flex flex-wrap items-center gap-x-4 gap-y-2 text-sm">
                        <span className="min-w-0">
                            {notes.length > 1 && <span className="mr-2 font-semibold text-[var(--vora-text-primary)]">{edition.narrators ?? edition.title}</span>}
                            <span style={{ color: state.mayBeAnotherEdition || state.status === 'Failed' ? 'var(--vora-warning-text)' : 'var(--vora-text-secondary)' }}>{text}</span>
                        </span>
                        {state.canBeMade && CAN_START.includes(state.status) && (
                            <Button type="button" size="sm" onClick={() => { void make(edition.id); }}>
                                {state.status === 'NotMade' ? 'Make read-along' : 'Try again'}
                            </Button>
                        )}
                    </li>
                ))}
            </ul>
        </section>
    );
}
