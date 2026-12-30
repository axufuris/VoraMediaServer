import type { ContinueWatchingTiles } from '../../../api/Users/profileService';
import { CONTINUE_WATCHING_TILES, continueWatchingTilesDetail, continueWatchingTilesOf } from '../../../utils/continueWatchingTiles';

export default function ContinueWatchingSection({ tiles, onChange }: { tiles: ContinueWatchingTiles; onChange: (tiles: ContinueWatchingTiles) => void }) {
    return (
        <section className="vora-card p-6">
            <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Continue Watching</h2>
            <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                How Home draws the titles you are part way through. Until you pick, this device uses what your server sets for everyone. Saved for this device with the rest of this page.
            </p>
            <div className="max-w-sm">
                <label htmlFor="playback-continue-watching-tiles" className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Tiles</label>
                <select
                    id="playback-continue-watching-tiles"
                    aria-describedby="playback-continue-watching-tiles-detail"
                    value={tiles}
                    onChange={e => onChange(continueWatchingTilesOf(e.target.value))}
                    className="w-full cursor-pointer rounded-[var(--vora-shape-field)] p-2.5 text-sm outline-none"
                    style={{ background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' }}
                >
                    {CONTINUE_WATCHING_TILES.map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
                </select>
                <p id="playback-continue-watching-tiles-detail" className="mb-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{continueWatchingTilesDetail(tiles)}</p>
            </div>
        </section>
    );
}
