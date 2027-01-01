import { useCallback, useState } from 'react';
import { createRoot } from 'react-dom/client';
import '../index.css';
import BookReader from '../components/Client/Reader/BookReader';
import { applyTheme } from '../theme/applyTheme';
import { voraAurora } from '../theme/clientTemplates/voraAurora';
import { voraCinema } from '../theme/clientTemplates/voraCinema';
import { voraLight } from '../theme/themes/voraLight';
import type { ReadingLocator } from './readingTypes';

const wanted = new URLSearchParams(window.location.search);
const server = wanted.get('server') ?? 'http://localhost:18190';
const book = wanted.get('book') ?? 'alice';
const templates = { light: voraLight, cinema: voraCinema, aurora: voraAurora };
applyTheme(templates[(wanted.get('template') ?? 'cinema') as keyof typeof templates]);
const placeKey = `reader_preview_${book}`;

// eslint-disable-next-line react-refresh/only-export-components
function Preview() {
    const [seconds, setSeconds] = useState(Number(wanted.get('seconds') ?? 0));
    const [playing, setPlaying] = useState(false);
    const getBaseUrl = useCallback(async () => {
        const answer = await (await fetch(`${server}/api/books/${book}/read-url`)).json() as { baseUrl: string };
        return server + answer.baseUrl;
    }, []);
    const saved = localStorage.getItem(placeKey);
    return (
        <BookReader
            getBaseUrl={getBaseUrl}
            place={saved ? JSON.parse(saved) as ReadingLocator : undefined}
            onSavePlace={place => localStorage.setItem(placeKey, JSON.stringify(place))}
            onClose={() => window.location.reload()}
            readAlong={{ seconds, playing, onToggle: () => setPlaying(before => !before), onSeek: setSeconds }}
        />
    );
}

createRoot(document.getElementById('root')!).render(<Preview />);
