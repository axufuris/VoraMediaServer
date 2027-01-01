import { useState } from 'react';
import { systemSettingsAdminService } from '../../../../api/System/systemSettingsAdminService';
import { SelectField, TextField } from '../../../Client/Primitives/Field';
import Button from '../../../Client/Primitives/Button';
import CheckboxRow from '../../Primitives/CheckboxRow';
import FieldLabel from '../../Primitives/FieldLabel';
import ScheduleZoneNote from '../../Primitives/ScheduleZoneNote';
import SettingsCard, { FieldHint } from './SettingsCard';
import type { ServerSettingsSectionProps } from './useServerSettingsForm';

const webpQuality = (qscale: number): number => Math.round((31 - Math.min(31, Math.max(2, qscale))) / 29 * 100);

export default function ThumbnailSettings({ settings, patch, serverId, showModal }: ServerSettingsSectionProps) {
    const [subtitleBackfillQueued, setSubtitleBackfillQueued] = useState(false);

    const backfillSubtitles = async () => {
        try {
            await systemSettingsAdminService.queueSubtitleBackfill(serverId);
            setSubtitleBackfillQueued(true);
        } catch {
            showModal('Error', 'Could not start preparing subtitles.', true);
        }
    };

    return (
        <>
            <SettingsCard title="Preview pictures on the seek bar" description="The small pictures people see while they drag along a video. Each library has its own switch under Libraries → Manage.">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>When to make them</FieldLabel>
                        <SelectField
                            value={settings.videoThumbnailGeneration}
                            onChange={e => patch({ videoThumbnailGeneration: Number(e.target.value) })}
                            className="max-w-md"
                        >
                            <option value={0}>Never on its own</option>
                            <option value={1}>When something is added</option>
                            <option value={2}>Once a day</option>
                            <option value={3}>When something is added, and once a day</option>
                        </SelectField>
                        <FieldHint>With "Never on its own", they are only made when you choose Regenerate on a library or a title.</FieldHint>
                    </div>
                    {(settings.videoThumbnailGeneration === 2 || settings.videoThumbnailGeneration === 3) && (
                        <div>
                            <FieldLabel>Time</FieldLabel>
                            <TextField
                                type="time"
                                value={settings.videoThumbnailScheduleTime}
                                onChange={e => patch({ videoThumbnailScheduleTime: e.target.value })}
                                className="w-40"
                            />
                            <ScheduleZoneNote setIn={settings.timeZonesBySchedule?.videoThumbnails} />
                        </div>
                    )}
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
                        <div>
                            <FieldLabel>One every (seconds)</FieldLabel>
                            <TextField
                                type="number"
                                min={2}
                                max={300}
                                value={settings.videoThumbnailIntervalSeconds}
                                onChange={e => patch({ videoThumbnailIntervalSeconds: parseInt(e.target.value) || 10 })}
                                className="w-32"
                            />
                            <FieldHint>A lower number shows more pictures and takes more space.</FieldHint>
                        </div>
                        <div>
                            <FieldLabel info="How wide each preview picture is. Larger pictures are sharper but take more disk space.">Width (px)</FieldLabel>
                            <TextField
                                type="number"
                                min={80}
                                max={1280}
                                value={settings.videoThumbnailWidth}
                                onChange={e => patch({ videoThumbnailWidth: parseInt(e.target.value) || 160 })}
                                className="w-32"
                            />
                        </div>
                        <div>
                            <FieldLabel info="How tall each preview picture is. Keep it in proportion to the width: 160 by 90 matches a widescreen video.">Height (px)</FieldLabel>
                            <TextField
                                type="number"
                                min={45}
                                max={720}
                                value={settings.videoThumbnailHeight}
                                onChange={e => patch({ videoThumbnailHeight: parseInt(e.target.value) || 90 })}
                                className="w-32"
                            />
                        </div>
                    </div>
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <div>
                            <FieldLabel>Picture quality</FieldLabel>
                            <TextField
                                type="number"
                                min={2}
                                max={31}
                                value={settings.videoThumbnailJpegQuality}
                                onChange={e => patch({ videoThumbnailJpegQuality: parseInt(e.target.value) || 9 })}
                                className="w-32"
                            />
                            <FieldHint>2 = best and largest, 31 = smallest. Thumbnails are saved as WebP at quality {webpQuality(settings.videoThumbnailJpegQuality)} of 100. The default, 9 (WebP 76), looks the same as higher settings at scrub-bar size and keeps files small. Changing it makes every title's thumbnails again.</FieldHint>
                        </div>
                        <div>
                            <FieldLabel>Pictures per row in each file</FieldLabel>
                            <TextField
                                type="number"
                                min={1}
                                max={20}
                                value={settings.videoThumbnailSpriteColumns}
                                onChange={e => patch({ videoThumbnailSpriteColumns: parseInt(e.target.value) || 10 })}
                                className="w-32"
                            />
                            <FieldHint>How Vora packs the pictures into files. It does not change what people see.</FieldHint>
                        </div>
                    </div>
                    <FieldHint>Changing the size, spacing or quality makes the pictures again for every title, except the ones you locked.</FieldHint>
                    <div>
                        <FieldLabel>Videos at once</FieldLabel>
                        <TextField
                            type="number"
                            min={1}
                            max={16}
                            value={settings.videoThumbnailConcurrency}
                            onChange={e => patch({ videoThumbnailConcurrency: parseInt(e.target.value) || 2 })}
                            className="w-32"
                        />
                        <FieldHint>Higher is faster but keeps the server busier.</FieldHint>
                    </div>
                    <div>
                        <CheckboxRow
                            checked={settings.videoThumbnailUseHardwareDecode}
                            onChange={v => patch({ videoThumbnailUseHardwareDecode: v })}
                            label="Use the graphics card"
                        />
                        <FieldHint>Only when hardware acceleration is on under Settings → Playback. Turn it off to leave the graphics card free for playback or other apps.</FieldHint>
                    </div>
                </div>
            </SettingsCard>

            <SettingsCard title="Get subtitles ready">
                <div className="space-y-4">
                    <div>
                        <CheckboxRow
                            checked={settings.preExtractSubtitlesOnScan}
                            onChange={v => patch({ preExtractSubtitlesOnScan: v })}
                            label="Prepare subtitles when something is added"
                        />
                        <FieldHint>
                            Takes the text subtitles out of each file ahead of time, so they show at once instead of
                            after a wait the first time. It works through one file at a time and pauses while anyone
                            is watching. Picture subtitles (PGS, VobSub) are not affected.
                        </FieldHint>
                    </div>
                    <div>
                        <Button type="button" onClick={backfillSubtitles} disabled={subtitleBackfillQueued}>
                            {subtitleBackfillQueued ? 'Started' : 'Prepare subtitles for everything I have'}
                        </Button>
                        <FieldHint>Goes through every video library once and prepares any subtitle that isn't ready yet.</FieldHint>
                    </div>
                </div>
            </SettingsCard>
        </>
    );
}
