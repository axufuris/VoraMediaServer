import type { BiographySource } from '../../../../api/Music/musicService';
import ExpandableText from '../../../../components/Client/Primitives/ExpandableText';

const SOURCE_NAMES: Record<BiographySource, string> = { LastFm: 'Last.fm', Wikipedia: 'Wikipedia' };

interface ArtistBiographyProps {
    text: string;
    source?: BiographySource | null;
}

export default function ArtistBiography({ text, source }: ArtistBiographyProps) {
    return (
        <section className="mt-10 max-w-3xl" aria-labelledby="artist-about">
            <h3 id="artist-about" className="mb-3 text-lg font-bold text-[var(--vora-text-primary)]">About</h3>
            <ExpandableText
                text={text}
                lines={4}
                className="whitespace-pre-line text-sm leading-relaxed text-[var(--vora-text-secondary)]"
            />
            {source && <div className="mt-2 text-xs text-[var(--vora-text-muted)]">From {SOURCE_NAMES[source]}</div>}
        </section>
    );
}
