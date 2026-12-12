// ListenBrainz's mark, beside a figure that comes from ListenBrainz. A simplified
// glyph of its two-tone logo in the MetaBrainz orange and purple; a third
// party's mark keeps its owner's colours in every template.
export default function ListenBrainzMark({ className = 'h-[1.1em] w-[1.1em]' }: { className?: string }) {
    return (
        <svg
            role="img"
            aria-label="ListenBrainz"
            viewBox="0 0 24 24"
            className={`inline-block shrink-0 ${className}`}
        >
            <path d="M12 1.5 2.5 7v10L12 22.5V1.5z" style={{ fill: 'var(--vora-listenbrainz-purple)' }} />
            <path d="M12 1.5 21.5 7v10L12 22.5V1.5z" style={{ fill: 'var(--vora-listenbrainz-orange)' }} />
            <path d="M7.5 8.5v7h3v-1.6H9.2V8.5H7.5z" style={{ fill: 'var(--vora-listenbrainz-orange)' }} />
            <path d="M13.3 8.5v7h2.2c1.3 0 2.1-.7 2.1-1.9 0-.8-.4-1.3-1-1.5.5-.3.8-.8.8-1.4 0-1.4-1-2.2-2.4-2.2h-1.7zm1.6 1.3h.2c.5 0 .8.3.8.8s-.3.8-.8.8h-.2V9.8zm0 2.9h.4c.6 0 .9.3.9.8s-.3.8-.9.8h-.4v-1.6z" style={{ fill: 'var(--vora-listenbrainz-purple)' }} />
        </svg>
    );
}
