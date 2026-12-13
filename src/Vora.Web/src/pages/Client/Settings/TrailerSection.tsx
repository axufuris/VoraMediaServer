import { useIsPhone } from '../../../hooks/useIsPhone';

export default function TrailerSection({ on, onChange }: { on: boolean; onChange: (on: boolean) => void }) {
    const isPhone = useIsPhone();
    if (isPhone) return null;

    return (
        <section className="vora-card p-6">
            <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Trailers</h2>
            <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                When a title has its own trailer file, its page plays it once in place of the backdrop image, with its sound fading in and out with the picture, then goes back to the image. It pauses while you scroll away and carries on when you come back, and the button on it mutes it. A trailer that would have to be converted to play here is skipped, and titles without one keep the image. Saved for this device with the rest of this page.
            </p>
            <label className="flex cursor-pointer items-center gap-3">
                <input id="playback-auto-play-trailers" type="checkbox" checked={on} onChange={e => onChange(e.target.checked)} className="h-4 w-4 cursor-pointer" />
                <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>Auto-play trailers</span>
            </label>
        </section>
    );
}
