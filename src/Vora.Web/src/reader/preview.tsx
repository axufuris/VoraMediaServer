import { useMemo, useState } from 'react';
import { createRoot } from 'react-dom/client';
import '../index.css';
import BookReader from '../components/Reader/BookReader';
import type { Annotation } from '../api/Books/annotationService';
import type { ReaderNotes } from '../components/Reader/useReaderNotes';
import { DialogProvider } from '../dialogs';
import { applyTheme } from '../theme/applyTheme';
import { voraAurora } from '../theme/clientTemplates/voraAurora';
import { voraCinema } from '../theme/clientTemplates/voraCinema';
import { voraLight } from '../theme/themes/voraLight';

const wanted = new URLSearchParams(window.location.search);
const server = wanted.get('server') ?? 'http://localhost:18190';
const book = wanted.get('book') ?? 'alice';
const templates = { light: voraLight, cinema: voraCinema, aurora: voraAurora };
applyTheme(templates[(wanted.get('template') ?? 'cinema') as keyof typeof templates]);
const placeKey = `reader_preview_${book}`;
const notesKey = `reader_preview_notes_${book}`;

function usePreviewNotes(): ReaderNotes {
    const [items, setItems] = useState<Annotation[]>(() => JSON.parse(localStorage.getItem(notesKey) ?? '[]') as Annotation[]);
    return useMemo(() => {
        const keep = (next: Annotation[]) => {
            localStorage.setItem(notesKey, JSON.stringify(next));
            setItems(next);
        };
        return {
            items,
            add: async annotation => {
                keep([...items, { ...annotation, id: String(Date.now()), createdAt: new Date().toISOString() }]);
                return true;
            },
            update: async (annotation, change) => keep(items.map(item => (item.id === annotation.id ? { ...item, ...change } : item))),
            remove: async annotation => keep(items.filter(item => item.id !== annotation.id)),
            saveAsFile: async () => false,
        };
    }, [items]);
}

// eslint-disable-next-line react-refresh/only-export-components
function Preview() {
    const [seconds, setSeconds] = useState(Number(wanted.get('seconds') ?? 0));
    const notes = usePreviewNotes();
    const [playing, setPlaying] = useState(false);
    const [startLocator] = useState(() => localStorage.getItem(placeKey));
    return (
        <BookReader
            title={wanted.get('title') ?? book}
            baseUrl={`${server}/api/books/read/${book}/`}
            startLocator={startLocator}
            onProgress={locator => localStorage.setItem(placeKey, locator)}
            canSearch
            notes={notes}
            onClose={() => window.location.reload()}
            readAlong={{
                seconds, playing, started: playing || seconds > 0, onSeek: setSeconds,
                onToggle: from => {
                    if (from !== undefined) setSeconds(from);
                    setPlaying(before => !before);
                },
            }}
        />
    );
}

createRoot(document.getElementById('root')!).render(<DialogProvider><Preview /></DialogProvider>);
