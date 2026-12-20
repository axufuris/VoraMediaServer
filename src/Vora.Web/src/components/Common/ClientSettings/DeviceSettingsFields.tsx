import { useId, type ChangeEvent } from 'react';
import type { DeviceSettingsVM } from '../../../api/Users/profileService';
import { BITRATE_CHOICES, RESOLUTION_CHOICES, type PlaybackChoice } from '../../../utils/playbackChoices';
import { SKIP_STEP_CHOICES, VOLUME_STEP_CHOICES } from '../../../utils/playerKeys';
import { CONTINUE_WATCHING_TILES, continueWatchingTilesDetail, continueWatchingTilesOf } from '../../../utils/continueWatchingTiles';

const selectClass = 'w-full cursor-pointer rounded-md p-2.5 text-sm outline-none';
const selectStyle = { background: 'var(--vora-bg-surface)', border: '1px solid var(--vora-border-subtle)', color: 'var(--vora-text-primary)' } as const;
const labelClass = 'mb-1.5 block text-xs font-semibold uppercase tracking-wider';

const skipChoices: readonly PlaybackChoice[] = SKIP_STEP_CHOICES.map(seconds => ({ value: seconds, label: `${seconds} seconds` }));
const volumeChoices: readonly PlaybackChoice[] = VOLUME_STEP_CHOICES.map(percent => ({ value: percent, label: `${percent}%` }));

function withCurrent(choices: readonly PlaybackChoice[], current: number): readonly PlaybackChoice[] {
    return choices.some(choice => choice.value === current) ? choices : [...choices, { value: current, label: String(current) }];
}

type NumberSetting = 'bitrate' | 'maxResolution' | 'skipBackSeconds' | 'skipForwardSeconds' | 'volumeStepPercent';

interface DeviceSettingsFieldsProps {
    settings: DeviceSettingsVM;
    onChange: (patch: Partial<DeviceSettingsVM>) => void;
}

export default function DeviceSettingsFields({ settings, onChange }: DeviceSettingsFieldsProps) {
    const id = useId();
    const pick = (key: NumberSetting) =>
        (event: ChangeEvent<HTMLSelectElement>) => onChange({ [key]: parseInt(event.target.value, 10) });

    const select = (key: NumberSetting, label: string, choices: readonly PlaybackChoice[]) => (
        <div>
            <label htmlFor={`${id}-${key}`} className={labelClass} style={{ color: 'var(--vora-text-muted)' }}>{label}</label>
            <select id={`${id}-${key}`} value={settings[key]} onChange={pick(key)} className={selectClass} style={selectStyle}>
                {withCurrent(choices, settings[key]).map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
            </select>
        </div>
    );

    const toggle = (key: 'soundOnClick' | 'soundOnNavOpen' | 'soundOnMove' | 'confirmExit' | 'autoPlayTrailers' | 'titleLogos', label: string) => (
        <label className="flex cursor-pointer items-center gap-3">
            <input type="checkbox" checked={settings[key]} onChange={event => onChange({ [key]: event.target.checked })} className="h-4 w-4 cursor-pointer" />
            <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>{label}</span>
        </label>
    );

    return (
        <div className="space-y-5">
            <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
                {select('bitrate', 'Maximum bitrate', BITRATE_CHOICES)}
                {select('maxResolution', 'Maximum resolution', RESOLUTION_CHOICES)}
                {select('skipBackSeconds', 'Skip back', skipChoices)}
                {select('skipForwardSeconds', 'Skip forward', skipChoices)}
                {select('volumeStepPercent', 'Up and Down change volume by', volumeChoices)}
                <div>
                    <label htmlFor={`${id}-continueWatchingTiles`} className={labelClass} style={{ color: 'var(--vora-text-muted)' }}>Continue Watching tiles</label>
                    <select id={`${id}-continueWatchingTiles`} aria-describedby={`${id}-continueWatchingTiles-detail`} value={settings.continueWatchingTiles} onChange={event => onChange({ continueWatchingTiles: continueWatchingTilesOf(event.target.value) })} className={selectClass} style={selectStyle}>
                        {CONTINUE_WATCHING_TILES.map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
                    </select>
                    <p id={`${id}-continueWatchingTiles-detail`} className="mb-0 mt-1.5 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{continueWatchingTilesDetail(settings.continueWatchingTiles)}</p>
                </div>
            </div>
            <div className="flex flex-wrap gap-x-6 gap-y-3">
                {toggle('soundOnClick', 'Sound on select')}
                {toggle('soundOnNavOpen', 'Sound on opening a menu')}
                {toggle('soundOnMove', 'Sound on moving')}
                {toggle('confirmExit', 'Ask before Back closes the app')}
                {toggle('autoPlayTrailers', 'Play trailers in place of backdrops')}
                {toggle('titleLogos', 'Show title logos in place of names')}
            </div>
        </div>
    );
}
