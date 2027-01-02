import type { HardwareCapabilities } from '../../../../api/System/systemSettingsAdminService';
import { useWindowsInstall } from '../../../../hooks/useWindowsInstall';
import HardwareAccelerationPicker from '../HardwareAccelerationPicker';
import { SelectField, TextField } from '../../../Client/Primitives/Field';
import FolderPathInput from '../../FolderBrowser/FolderPathInput';
import CheckboxRow from '../../Primitives/CheckboxRow';
import FieldLabel from '../../Primitives/FieldLabel';
import InfoTip from '../../Primitives/InfoTip';
import SettingsCard, { FieldHint } from './SettingsCard';
import type { ServerSettingsSectionProps } from './useServerSettingsForm';

interface PlaybackSettingsProps extends ServerSettingsSectionProps {
    hardware: HardwareCapabilities | null;
}

export default function PlaybackSettings({ settings, patch, serverId, hardware }: PlaybackSettingsProps) {
    const windowsInstall = useWindowsInstall(serverId);
    return (
        <>
            <SettingsCard title="Which version plays">
                <FieldLabel info="What Vora aims for when it picks which version and audio track to play. Best quality converts when the player can't handle a file (called Client Preference elsewhere). Least work avoids converting (Direct). Slow connections stays under the bitrate limit (Bitrate).">When a title has several versions or tracks</FieldLabel>
                <SelectField
                    value={settings.streamingProfile || 0}
                    onChange={e => patch({ streamingProfile: parseInt(e.target.value, 10) })}
                    className="max-w-xl"
                >
                    <option value={0}>Best quality: what each player can handle or the viewer picked, converting when needed</option>
                    <option value={1}>Least work for the server: the best that plays without converting</option>
                    <option value={2}>Slow connections: the best that fits the bitrate limit</option>
                </SelectField>
                <FieldHint>Applies to everyone, in every app.</FieldHint>
            </SettingsCard>

            <SettingsCard title="Hardware acceleration">
                <div className="space-y-6">
                    <div className="space-y-4">
                        <HardwareAccelerationPicker
                            idPrefix="core-hw"
                            type={settings.hardwareAccelerationType}
                            device={settings.hardwareTranscodingDevice || 'Auto'}
                            hardware={hardware}
                            serverId={serverId}
                            onChange={(type, device) => patch({ hardwareAccelerationType: type, hardwareTranscodingDevice: device })}
                        />
                        <div className="flex flex-wrap gap-x-6 gap-y-3">
                            <CheckboxRow
                                checked={settings.useHardwareAcceleration}
                                disabled={settings.hardwareAccelerationType === 'Off'}
                                onChange={v => patch({ useHardwareAcceleration: v })}
                                label="Hardware decoding"
                                info="Lets the graphics card read the video, for playback and for finding intros and making thumbnails. This is the main switch: with it off, the card isn't used at all and the processor does everything."
                            />
                            <CheckboxRow
                                checked={settings.useHardwareEncoding}
                                disabled={settings.hardwareAccelerationType === 'Off'}
                                onChange={v => patch({ useHardwareEncoding: v })}
                                label="Hardware encoding"
                                info="Lets the graphics card also write the converted video, which is much faster than the processor. It needs Hardware decoding on."
                            />
                        </div>
                        <FieldHint>Auto tests NVIDIA, then Intel Quick Sync, then {windowsInstall ? 'AMD AMF' : 'VAAPI'}, and uses the first that works. If the GPU can't start a stream, Vora retries it on the CPU.</FieldHint>
                    </div>

                    <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                        <div>
                            <FieldLabel info="How many videos the graphics card may convert at the same time. Leave it on Unlimited unless your card struggles or its maker limits it.">Videos at once on the graphics card</FieldLabel>
                            <SelectField
                                value={settings.maxGpuTranscodes}
                                onChange={e => patch({ maxGpuTranscodes: Number(e.target.value) })}
                            >
                                <option value={0}>Unlimited</option>
                                {[...Array(20)].map((_, i) => <option key={i + 1} value={i + 1}>{i + 1}</option>)}
                            </SelectField>
                        </div>
                        <div>
                            <FieldLabel info="How many videos the processor may convert at the same time. A lower number keeps the server responsive. Once both limits are reached, the next video that needs converting is refused.">Videos at once on the processor</FieldLabel>
                            <SelectField
                                value={settings.maxCpuTranscodes}
                                onChange={e => patch({ maxCpuTranscodes: Number(e.target.value) })}
                            >
                                <option value={0}>Unlimited</option>
                                {[...Array(20)].map((_, i) => <option key={i + 1} value={i + 1}>{i + 1}</option>)}
                            </SelectField>
                        </div>
                    </div>

                    <FieldHint>
                        These count everything the server converts: a movie or show, a Live TV channel a player can't show as it is, and a finished recording. Vora uses the graphics card up to its limit, then the processor. Past both, playback is refused and a recording waits. Video sent as it is doesn't count.
                    </FieldHint>
                </div>
            </SettingsCard>

            <SettingsCard title="Converting video">
                <div className="space-y-6">
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                        <div>
                            <FieldLabel info="The balance between speed and picture quality when Vora converts video for playback. Automatic suits most servers. Higher quality looks better at the same size but works the CPU or GPU harder, and the last choice can be too slow to keep up on a modest machine.">Speed or quality</FieldLabel>
                            <SelectField
                                value={settings.transcodeQuality}
                                onChange={e => patch({ transcodeQuality: Number(e.target.value) })}
                            >
                                <option value={0}>Automatic</option>
                                <option value={1}>Faster</option>
                                <option value={2}>Better quality</option>
                                <option value={3}>Best quality, very slow</option>
                            </SelectField>
                        </div>
                        <div>
                            <FieldLabel info="How hard the CPU works when a finished DVR recording is converted. Slower presets make smaller files but take longer. Playback isn't affected.">Speed for recordings</FieldLabel>
                            <SelectField
                                value={settings.backgroundX264Preset}
                                onChange={e => patch({ backgroundX264Preset: Number(e.target.value) })}
                            >
                                <option value={0}>Ultra Fast</option>
                                <option value={1}>Super Fast</option>
                                <option value={2}>Very Fast</option>
                                <option value={3}>Faster</option>
                                <option value={4}>Fast</option>
                                <option value={5}>Medium</option>
                                <option value={6}>Slow</option>
                                <option value={7}>Slower</option>
                                <option value={8}>Very Slow</option>
                            </SelectField>
                        </div>
                    </div>

                    <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                        <div>
                            <FieldLabel info="Where the pieces of a converted video are kept while it plays. Use a fast disk with several GB free. Vora clears the files itself, so don't point it at a folder that holds anything else.">Folder for temporary files</FieldLabel>
                            <FolderPathInput
                                value={settings.transcoderTempDirectory}
                                onChange={v => patch({ transcoderTempDirectory: v })}
                                placeholder="/transcode"
                                serverId={serverId}
                                modalTitle="Select the folder for temporary files"
                            />
                        </div>
                        <div>
                            <FieldLabel>Convert ahead by (seconds)</FieldLabel>
                            <TextField
                                type="number"
                                min={0}
                                value={settings.transcoderThrottleBuffer ?? 60}
                                onChange={e => patch({ transcoderThrottleBuffer: parseInt(e.target.value) || 0 })}
                            />
                            <FieldHint>
                                How far converting may run ahead of the viewer before it pauses, so a paused video does not keep the server busy. It picks up again by itself. At least 30 seconds; 0 lets every video convert to the end.
                            </FieldHint>
                        </div>
                    </div>

                    <div>
                        <FieldLabel>Speed for Live TV</FieldLabel>
                        <SelectField
                            value={settings.liveTvX264Preset}
                            onChange={e => patch({ liveTvX264Preset: Number(e.target.value) })}
                            className="max-w-xs"
                        >
                            <option value={0}>Ultra Fast</option>
                            <option value={1}>Super Fast</option>
                            <option value={2}>Very Fast</option>
                            <option value={3}>Faster</option>
                            <option value={4}>Fast</option>
                        </SelectField>
                        <FieldHint>
                            How hard the CPU works when it converts a live TV channel your player can't play. A faster preset uses less CPU (Super Fast about a fifth less than Very Fast, Ultra Fast about half) and makes a larger stream at the same quality, which matters over a slow connection. A GPU encode isn't affected.
                        </FieldHint>
                    </div>

                    <div className="pt-4 border-t border-[var(--vora-border-subtle)]">
                        <FieldLabel info="HEVC (H.265) makes smaller files than H.264 at the same quality, but not every player supports it. For playback it is only used to keep HDR in a converted video. It also decides whether converted DVR recordings are saved as HEVC. Never turns both off.">Convert to HEVC (H.265)</FieldLabel>
                        <SelectField
                            value={settings.enableHevcEncoding}
                            onChange={e => patch({ enableHevcEncoding: Number(e.target.value) })}
                            className="max-w-md"
                        >
                            <option value={0}>Never</option>
                            <option value={1}>HEVC sources only</option>
                            <option value={2}>Always available</option>
                        </SelectField>
                    </div>

                    <div className="space-y-3 pt-4 border-t border-[var(--vora-border-subtle)]">
                        <CheckboxRow
                            checked={settings.disableVideoTranscoding}
                            onChange={v => patch({ disableVideoTranscoding: v })}
                            label="Never convert video"
                            info="Vora will never convert video, including live TV and recordings. It saves a weak server from heavy work, but a title that a player can't show as it is won't play there."
                        />
                        <CheckboxRow
                            checked={settings.enableHevcOptimization}
                            onChange={v => patch({ enableHevcOptimization: v })}
                            label="Make HEVC video smaller (NVIDIA)"
                            info="Makes HEVC video smaller on an NVIDIA card, with a little less detail. It has no effect on other cards or on the processor."
                        />
                    </div>
                </div>
            </SettingsCard>

            <SettingsCard title="HDR and Dolby Vision">
                <div className="space-y-6">
                    <div className="space-y-3">
                        <CheckboxRow
                            checked={settings.enableHdrToneMapping}
                            onChange={v => patch({ enableHdrToneMapping: v })}
                            label="Correct HDR colors on screens without HDR"
                            info="Corrects the colors when an HDR video is converted for a screen without HDR. With it off, those videos can look grey and washed out."
                        />
                        <div className="flex items-center gap-3 pt-1 pl-7">
                            <div className="flex w-44 items-center gap-1.5">
                                <label className="text-xs font-medium text-[var(--vora-text-secondary)]">Method</label>
                                <InfoTip label="Method">How bright HDR highlights are squeezed into a normal picture. Hable is a good default and keeps detail in bright areas. Mobius and Reinhard look a little brighter. Clip, Linear and Gamma are simpler and can lose highlights.</InfoTip>
                            </div>
                            <SelectField
                                value={settings.tonemappingAlgorithm || 'hable'}
                                onChange={e => patch({ tonemappingAlgorithm: e.target.value })}
                                disabled={!settings.enableHdrToneMapping}
                                aria-label="HDR color method"
                                className="w-56"
                            >
                                <option value="linear">Linear</option>
                                <option value="gamma">Gamma</option>
                                <option value="clip">Clip</option>
                                <option value="reinhard">Reinhard</option>
                                <option value="hable">Hable</option>
                                <option value="mobius">Mobius</option>
                            </SelectField>
                        </div>
                        <CheckboxRow
                            checked={settings.preserveHdrInTranscodes}
                            onChange={v => patch({ preserveHdrInTranscodes: v })}
                            label="Keep HDR when converting, for players that show it"
                        />
                        <FieldHint>
                            When a video has to be converted and the player shows HDR, the picture stays HDR. It needs a graphics card that can make 10-bit HEVC (Test hardware tells you) and Convert to HEVC not set to Never.
                        </FieldHint>
                        <CheckboxRow
                            checked={settings.convertDolbyVisionProfile7}
                            onChange={v => patch({ convertDolbyVisionProfile7: v })}
                            label="Convert Dolby Vision profile 7 to 8.1 for players that show 8.1"
                        />
                        <FieldHint>
                            Blu-ray rips carry Dolby Vision as profile 7, which most players can't decode; they show its HDR10 picture instead. For a player that shows Dolby Vision 8.1, Vora streams the video as it is and rewrites its Dolby Vision data as 8.1, dropping the enhancement layer, so the picture keeps its Dolby Vision. Nothing is re-encoded.
                        </FieldHint>
                    </div>
                </div>
            </SettingsCard>

            <SettingsCard title="Subtitles">
                    <div>
                        <CheckboxRow
                            checked={settings.autoEnableSubtitlesForForeignAudio}
                            onChange={v => patch({ autoEnableSubtitlesForForeignAudio: v })}
                            label="Turn on subtitles when the audio is in another language"
                        />
                        <FieldHint>
                            When a title's audio is in a language other than the language set under General, playback
                            starts with the full subtitles in your language instead of none, or a forced track when the
                            file has no full ones. Otherwise only forced subtitles turn on by themselves (never a track the
                            file just marks as default), and choosing a subtitle yourself always wins.
                        </FieldHint>
                    </div>
            </SettingsCard>

            <SettingsCard title="Offline downloads">
                <FieldLabel htmlFor="offline-days">How long downloads work without the server (days)</FieldLabel>
                <TextField
                    id="offline-days"
                    type="number"
                    min={0}
                    max={365}
                    value={settings.offlineDays}
                    onChange={e => patch({ offlineDays: parseInt(e.target.value) || 0 })}
                    className="max-w-[8rem]"
                />
                <FieldHint>
                    After this many days without reaching the server, an app locks what it has saved until it connects again. 0 means no limit. Who may save titles is set per account under Users & Access.
                </FieldHint>

                <div className="mt-5">
                    <FieldLabel htmlFor="offline-copy-limit">Space for smaller copies (GB)</FieldLabel>
                    <TextField
                        id="offline-copy-limit"
                        type="number"
                        min={0}
                        max={10000}
                        value={settings.offlineCopyLimitGb}
                        onChange={e => patch({ offlineCopyLimitGb: parseInt(e.target.value) || 0 })}
                        className="max-w-[8rem]"
                    />
                    <FieldHint>
                        The server makes a 1080p or 720p copy of a film or episode when somebody picks that size. One is made at a time, and it waits while anybody is watching something that has to be converted. A copy is removed once it has been collected, or after 7 days. 0 means no smaller copies.
                    </FieldHint>
                </div>
            </SettingsCard>
        </>
    );
}
