import { useId, type ChangeEvent } from 'react';
import type { DeviceSettingsVM } from '../../../api/Users/profileService';
import { BITRATE_CHOICES, RESOLUTION_CHOICES, type PlaybackChoice } from '../../../utils/playbackChoices';
import { SKIP_STEP_CHOICES, VOLUME_STEP_CHOICES } from '../../../utils/playerKeys';
import { CONTINUE_WATCHING_TILES, continueWatchingTilesDetail, continueWatchingTilesOf } from '../../../utils/continueWatchingTiles';
import InfoTip from '../../Admin/Primitives/InfoTip';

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

    const select = (key: NumberSetting, label: string, choices: readonly PlaybackChoice[], info: string) => (
        <div>
            <div className="mb-1.5 flex items-center gap-1.5">
                <label htmlFor={`${id}-${key}`} className="block text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>{label}</label>
                <InfoTip label={label}>{info}</InfoTip>
            </div>
            <select id={`${id}-${key}`} value={settings[key]} onChange={pick(key)} className={selectClass} style={selectStyle}>
                {withCurrent(choices, settings[key]).map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
            </select>
        </div>
    );

    const toggle = (key: 'soundOnClick' | 'soundOnNavOpen' | 'soundOnMove' | 'confirmExit' | 'autoPlayTrailers' | 'titleLogos', label: string, info: string) => (
        <div className="flex items-center gap-1.5">
            <label className="flex cursor-pointer items-center gap-3">
                <input type="checkbox" checked={settings[key]} onChange={event => onChange({ [key]: event.target.checked })} className="h-4 w-4 cursor-pointer" />
                <span className="text-sm" style={{ color: 'var(--vora-text-primary)' }}>{label}</span>
            </label>
            <InfoTip label={label}>{info}</InfoTip>
        </div>
    );

    return (
        <div className="space-y-5">
            <div className="grid grid-cols-1 gap-5 md:grid-cols-2">
                {select('bitrate', 'Maximum bitrate', BITRATE_CHOICES, 'The most data a stream may use on this device. Lower it for a slow connection. Larger files are then converted to fit.')}
                {select('maxResolution', 'Maximum resolution', RESOLUTION_CHOICES, 'The sharpest picture this device asks for. Lower it to save data or on an older device.')}
                {select('skipBackSeconds', 'Skip back', skipChoices, 'How far one press of the back button or key jumps in the player.')}
                {select('skipForwardSeconds', 'Skip forward', skipChoices, 'How far one press of the forward button or key jumps in the player.')}
                {select('volumeStepPercent', 'Up and Down change volume by', volumeChoices, 'How much louder or quieter each press of the Up or Down key makes the player.')}
                <div>
                    <label htmlFor={`${id}-continueWatchingTiles`} className={labelClass} style={{ color: 'var(--vora-text-muted)' }}>Continue Watching tiles</label>
                    <select id={`${id}-continueWatchingTiles`} aria-describedby={`${id}-continueWatchingTiles-detail`} value={settings.continueWatchingTiles} onChange={event => onChange({ continueWatchingTiles: continueWatchingTilesOf(event.target.value) })} className={selectClass} style={selectStyle}>
                        {CONTINUE_WATCHING_TILES.map(choice => <option key={choice.value} value={choice.value}>{choice.label}</option>)}
                    </select>
                    <p id={`${id}-continueWatchingTiles-detail`} className="mb-0 mt-1.5 text-xs" style={{ color: 'var(--vora-text-muted)' }}>{continueWatchingTilesDetail(settings.continueWatchingTiles)}</p>
                </div>
            </div>
            <div className="flex flex-wrap gap-x-6 gap-y-3">
                {toggle('soundOnClick', 'Sound on select', 'Plays a short sound when something is picked.')}
                {toggle('soundOnNavOpen', 'Sound on opening a menu', 'Plays a short sound when the menu opens.')}
                {toggle('soundOnMove', 'Sound on moving', 'Plays a short sound each time the highlight moves, as on many TVs.')}
                {toggle('confirmExit', 'Ask before Back closes the app', 'Shows a question before the app closes, so one press of Back too many does not close it.')}
                {toggle('autoPlayTrailers', 'Play trailers in place of backdrops', 'A title page plays a trailer stored with the title once, where the still picture is. Only trailers saved beside your files are used.')}
                {toggle('titleLogos', 'Show title logos in place of names', 'Shows the drawn logo of a movie or show at the top of its page. Titles without a logo keep the plain name.')}
            </div>
        </div>
    );
}
