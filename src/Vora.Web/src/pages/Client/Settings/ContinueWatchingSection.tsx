import type { ContinueWatchingTiles } from '../../../api/Users/profileService';
import { CONTINUE_WATCHING_TILES, continueWatchingTilesDetail, continueWatchingTilesOf } from '../../../utils/continueWatchingTiles';
import { SelectField } from '../../../components/Client/Primitives/Field';

export default function ContinueWatchingSection({ tiles, onChange }: { tiles: ContinueWatchingTiles; onChange: (tiles: ContinueWatchingTiles) => void }) {
    return (
        <section className="vora-card p-6">
            <h2 className="m-0 mb-1 text-base font-semibold" style={{ color: 'var(--vora-text-primary)' }}>Continue Watching</h2>
            <p className="m-0 mb-5 text-sm" style={{ color: 'var(--vora-text-muted)' }}>
                How Home draws the titles you are part way through. Until you pick, this device uses what your server sets for everyone. Saved for this device with the rest of this page.
            </p>
            <div className="max-w-sm">
                <label htmlFor="playback-continue-watching-tiles" className="mb-1.5 block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>Tiles</label>
                <SelectField
                    id="playback-continue-watching-tiles"
                    aria-describedby="playback-continue-watching-tiles-detail"
                    value={tiles}
                    onChange={e => onChange(continueWatchingTilesOf(e.target.value))}
                    className="w-full"
                >
                    {CONTINUE_WATCHING_TILES.map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
                </SelectField>
                <p id="playback-continue-watching-tiles-detail" className="mb-0 mt-2 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{continueWatchingTilesDetail(tiles)}</p>
            </div>
        </section>
    );
}
