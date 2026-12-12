import { useState } from 'react';
import { autoPlayTrailers, setAutoPlayTrailers } from '../../../utils/autoPlayTrailers';
import { useIsPhone } from '../../../hooks/useIsPhone';

export default function TrailerSection() {
    const isPhone = useIsPhone();
    const [on, setOn] = useState(autoPlayTrailers);

    const change = (next: boolean) => {
        setAutoPlayTrailers(next);
        setOn(next);
    };

    if (isPhone) return null;

    return (
        <section className="vora-card p-6">
            <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Trailers</h2>
            <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                Saved on this device as soon as you change it. When a title has its own trailer file, its page plays it once in place of the backdrop image, with its sound fading in and out with the picture. If your browser blocks videos that start with sound, it plays muted. Titles without one keep the image.
            </p>
            <label className="flex cursor-pointer items-center gap-3">
                <input id="playback-auto-play-trailers" type="checkbox" checked={on} onChange={e => change(e.target.checked)} className="h-4 w-4 cursor-pointer" />
                <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>Auto-play trailers</span>
            </label>
        </section>
    );
}
