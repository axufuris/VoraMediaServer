export default function TitleLogosSection({ on, onChange }: { on: boolean; onChange: (on: boolean) => void }) {
    return (
        <section className="vora-card p-6">
            <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Title logos</h2>
            <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                When a title has a logo, its page shows the logo in place of the name. Titles without one, or whose logo can't be loaded, keep the name. Saved for this device with the rest of this page.
            </p>
            <label className="flex cursor-pointer items-center gap-3">
                <input id="playback-title-logos" type="checkbox" checked={on} onChange={e => onChange(e.target.checked)} className="h-4 w-4 cursor-pointer" />
                <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>Show title logos</span>
            </label>
        </section>
    );
}
