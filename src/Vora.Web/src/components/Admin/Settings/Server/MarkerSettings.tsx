import { SelectField, TextField } from '../../../Client/Primitives/Field';
import CheckboxRow from '../../Primitives/CheckboxRow';
import FieldLabel from '../../Primitives/FieldLabel';
import ScheduleZoneNote from '../../Primitives/ScheduleZoneNote';
import SettingsCard, { FieldHint } from './SettingsCard';
import type { ServerSettingsSectionProps } from './useServerSettingsForm';

export default function MarkerSettings({ settings, patch }: ServerSettingsSectionProps) {
    return (
        <>
            <SettingsCard title="Find intros and credits on this server">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>When to look</FieldLabel>
                        <SelectField
                            value={settings.runDetections}
                            onChange={e => patch({ runDetections: Number(e.target.value) })}
                            className="max-w-md"
                        >
                            <option value={0}>Never on its own</option>
                            <option value={1}>When something is added</option>
                            <option value={2}>Once a day</option>
                            <option value={3}>When something is added, and once a day</option>
                        </SelectField>
                        <FieldHint>Vora listens to and looks at each file to find where the intro and credits are, so people can skip them. With "Never on its own", it only happens when you choose Analyze on a library or a title.</FieldHint>
                    </div>
                    {(settings.runDetections === 2 || settings.runDetections === 3) && (
                        <div>
                            <FieldLabel info="The time of day the detection pass starts, in your time zone. Pick a time when nobody is watching, because it reads through every new file.">Time</FieldLabel>
                            <TextField
                                type="time"
                                value={settings.detectionScheduleTime}
                                onChange={e => patch({ detectionScheduleTime: e.target.value })}
                                className="w-auto"
                            />
                            <ScheduleZoneNote setIn={settings.timeZonesBySchedule?.detection} />
                        </div>
                    )}
                </div>
            </SettingsCard>

            <SettingsCard title="Get skip markers online">
                <div className="space-y-4">
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        For libraries set to use online markers, under Libraries → Manage. TheIntroDB and other sources are set up under Plugins.
                    </p>
                    <div>
                        <FieldLabel>Daily sync time</FieldLabel>
                        <TextField
                            type="time"
                            value={settings.onlineMarkersSyncTime}
                            onChange={e => patch({ onlineMarkersSyncTime: e.target.value })}
                            className="w-auto"
                        />
                        <ScheduleZoneNote setIn={settings.timeZonesBySchedule?.onlineMarkers} />
                        <FieldHint>New titles are looked up as soon as they are added. Once a day, Vora also looks up the ones it has not asked about yet, asks again about older ones, and shares markers you corrected by hand if you turned sharing on.</FieldHint>
                    </div>
                    <div>
                        <FieldLabel>Ask again after (days)</FieldLabel>
                        <TextField
                            type="number"
                            min={0}
                            max={365}
                            value={settings.onlineMarkersRefreshDays}
                            onChange={e => patch({ onlineMarkersRefreshDays: Math.max(0, parseInt(e.target.value) || 0) })}
                            className="w-32"
                        />
                        <FieldHint>How long before Vora asks about a title again, to pick up corrections. 0 asks only once.</FieldHint>
                    </div>
                </div>
            </SettingsCard>

            <SettingsCard title="Fine-tuning" description="The defaults suit most libraries. Change these only if intros or credits are found in the wrong place.">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>What counts as silence (dB)</FieldLabel>
                        <TextField
                            type="number"
                            min={-40}
                            max={0}
                            value={settings.silenceThresholdOffsetDb}
                            onChange={e => patch({ silenceThresholdOffsetDb: parseInt(e.target.value) || -12 })}
                            className="w-32"
                        />
                        <FieldHint>How far below a file's average volume counts as silence. Usually -12. A lower number, such as -18, counts only quieter moments.</FieldHint>
                    </div>
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <div>
                            <FieldLabel info="How long a quiet stretch in a movie must last to count as a possible start or end of the credits. Raise it if quiet scenes are mistaken for a break, lower it if real breaks are missed.">Shortest silence in a movie (seconds)</FieldLabel>
                            <TextField
                                type="number"
                                min={0.2}
                                max={10}
                                step={0.1}
                                value={settings.silenceMinDurationMovieSec}
                                onChange={e => patch({ silenceMinDurationMovieSec: parseFloat(e.target.value) || 1.5 })}
                                className="w-32"
                            />
                        </div>
                        <div>
                            <FieldLabel info="The same for TV episodes, where breaks around the intro and credits are shorter.">Shortest silence in an episode (seconds)</FieldLabel>
                            <TextField
                                type="number"
                                min={0.2}
                                max={10}
                                step={0.1}
                                value={settings.silenceMinDurationEpisodeSec}
                                onChange={e => patch({ silenceMinDurationEpisodeSec: parseFloat(e.target.value) || 1.0 })}
                                className="w-32"
                            />
                        </div>
                    </div>
                    <div>
                        <FieldLabel>Shortest black screen (seconds)</FieldLabel>
                        <TextField
                            type="number"
                            min={0.1}
                            max={10}
                            step={0.1}
                            value={settings.blackFrameMinDurationSec}
                            onChange={e => patch({ blackFrameMinDurationSec: parseFloat(e.target.value) || 0.5 })}
                            className="w-32"
                        />
                        <FieldHint>How long the picture must stay black to count as a break. Vora looks for breaks where the sound stops too.</FieldHint>
                    </div>
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <div>
                            <FieldLabel>How far apart in a season (seconds)</FieldLabel>
                            <TextField
                                type="number"
                                min={1}
                                max={60}
                                value={settings.episodeIntroClusterToleranceSec}
                                onChange={e => patch({ episodeIntroClusterToleranceSec: parseInt(e.target.value) || 5 })}
                                className="w-32"
                            />
                            <FieldHint>Intros this close together in different episodes count as the same place.</FieldHint>
                        </div>
                        <div>
                            <FieldLabel>Episodes that must agree (%)</FieldLabel>
                            <TextField
                                type="number"
                                min={50}
                                max={100}
                                value={settings.episodeIntroClusterMinAgreementPct}
                                onChange={e => patch({ episodeIntroClusterMinAgreementPct: parseInt(e.target.value) || 70 })}
                                className="w-32"
                            />
                            <FieldHint>When this many episodes of a season agree, the others follow them.</FieldHint>
                        </div>
                    </div>
                    <div>
                        <FieldLabel>Titles at once</FieldLabel>
                        <TextField
                            type="number"
                            min={1}
                            max={16}
                            value={settings.analyzeConcurrency}
                            onChange={e => patch({ analyzeConcurrency: parseInt(e.target.value) || 2 })}
                            className="w-32"
                        />
                        <FieldHint>Higher is faster but keeps the server busier.</FieldHint>
                    </div>
                    <div>
                        <CheckboxRow
                            checked={settings.analyzeUseHardwareDecode}
                            onChange={v => patch({ analyzeUseHardwareDecode: v })}
                            label="Use the graphics card"
                        />
                        <FieldHint>Only when hardware acceleration is on under Settings → Playback. Turn it off to leave the graphics card free for playback or other apps.</FieldHint>
                    </div>
                </div>
            </SettingsCard>
        </>
    );
}
