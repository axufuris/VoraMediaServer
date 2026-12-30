import { useEffect, useState, useCallback } from 'react';
import { systemSettingsAdminService, type HardwareCapabilities, type ServerSettings } from '../../../api/System/systemSettingsAdminService';
import { libraryAdminService } from '../../../api/Media/libraryAdminService';
import FolderPathInput from '../FolderBrowser/FolderPathInput';
import { useWindowsInstall } from '../../../hooks/useWindowsInstall';
import HardwareAccelerationPicker from './HardwareAccelerationPicker';
import { METADATA_LANGUAGES, SCHEDULE_TIME_ZONES } from '../../../utils/serverSettingOptions';
import FieldLabel from '../Primitives/FieldLabel';
import WithInfo from '../Primitives/WithInfo';
import InfoTip from '../Primitives/InfoTip';

interface CoreSettingsTabProps {
    serverId?: string;
    scanners: { id: string, name: string }[];
    hardware: HardwareCapabilities | null;
    showModal: (title: string, message: string, isError?: boolean) => void;
}

function SettingsCard({ title, children, headingControl }: { title: string, children: React.ReactNode, headingControl?: React.ReactNode }) {
    return (
        <section className="vora-card p-6">
            <h3 className="text-base font-semibold text-[var(--vora-text-primary)] mb-4 flex items-center gap-2">
                {headingControl}
                {title}
            </h3>
            {children}
        </section>
    );
}

const webpQuality = (qscale: number): number => Math.round((31 - Math.min(31, Math.max(2, qscale))) / 29 * 100);

function FieldHint({ children }: { children: React.ReactNode }) {
    return <p className="text-xs text-[var(--vora-text-muted)] mt-2">{children}</p>;
}

function Checkbox({ checked, onChange, label, info, disabled = false }: { checked: boolean, onChange: (v: boolean) => void, label: string, info?: React.ReactNode, disabled?: boolean }) {
    return (
        <WithInfo label={label} info={info}>
            <label className={`flex items-center gap-3 group select-none ${disabled ? 'cursor-not-allowed opacity-50' : 'cursor-pointer'}`}>
                <input
                    type="checkbox"
                    checked={checked}
                    disabled={disabled}
                    onChange={e => onChange(e.target.checked)}
                    className="w-4 h-4 accent-[var(--vora-accent-500)] cursor-pointer disabled:cursor-not-allowed"
                />
                <span className="text-sm text-[var(--vora-text-primary)] group-hover:text-[var(--vora-text-secondary)] transition-colors">{label}</span>
            </label>
        </WithInfo>
    );
}

export default function CoreSettingsTab({ serverId, scanners, hardware, showModal }: CoreSettingsTabProps) {
    const windowsInstall = useWindowsInstall(serverId);
    const [serverSettings, setServerSettings] = useState<ServerSettings | null>(null);
    const [isSaving, setIsSaving] = useState(false);
    const [subtitleBackfillQueued, setSubtitleBackfillQueued] = useState(false);
    const [subTab, setSubTab] = useState<'general' | 'scanning' | 'transcoding' | 'analysis' | 'thumbnails'>('general');

    const loadServerSettings = useCallback(async () => {
        try {
            const data = await systemSettingsAdminService.getServerSettings(serverId);
            setServerSettings(data);
        } catch {
            showModal('Error', 'Failed to load server settings.', true);
        }
    }, [serverId, showModal]);

    useEffect(() => {
        loadServerSettings();
    }, [loadServerSettings]);

    const backfillSubtitles = async () => {
        try {
            await systemSettingsAdminService.queueSubtitleBackfill(serverId);
            setSubtitleBackfillQueued(true);
        } catch {
            showModal('Error', 'Failed to queue the subtitle backfill.', true);
        }
    };

    const handleSaveCore = async (e: React.SyntheticEvent) => {
        e.preventDefault();
        if (!serverSettings) return;
        setIsSaving(true);
        try {
            await systemSettingsAdminService.updateServerSettings(serverSettings, serverId);
            showModal('Success', 'Server settings saved successfully.');
        } catch {
            showModal('Error', 'Failed to save server settings.', true);
        } finally {
            setIsSaving(false);
        }
    };

    if (!serverSettings) return <div className="vora-skeleton h-32 mt-6" />;

    return (
        <div className="pt-2 space-y-4">
            <div className="flex flex-wrap gap-1 border-b border-[var(--vora-border-subtle)]">
                {([
                    { key: 'general', label: 'General' },
                    { key: 'scanning', label: 'Scanning' },
                    { key: 'transcoding', label: 'Transcoding' },
                    { key: 'analysis', label: 'Analysis' },
                    { key: 'thumbnails', label: 'Thumbnails' },
                ] as const).map(t => (
                    <button
                        key={t.key}
                        type="button"
                        onClick={() => setSubTab(t.key)}
                        className={`px-3 py-2 text-sm font-medium -mb-px border-b-2 transition-colors ${subTab === t.key ? 'border-[var(--vora-accent-500)] text-[var(--vora-accent-text)]' : 'border-transparent text-[var(--vora-text-muted)] hover:text-[var(--vora-text-secondary)]'}`}
                    >
                        {t.label}
                    </button>
                ))}
            </div>
            <form onSubmit={handleSaveCore} className="space-y-6">
            {subTab === 'general' && (<>
            <SettingsCard title="Subtitles">
                <div className="space-y-4">
                    <div>
                        <Checkbox
                            checked={serverSettings.preExtractSubtitlesOnScan}
                            onChange={v => setServerSettings({ ...serverSettings, preExtractSubtitlesOnScan: v })}
                            label="Pre-extract text subtitles on scan"
                        />
                        <FieldHint>
                            Converts embedded text subtitles (SRT, ASS, and similar) to WebVTT in the background after a
                            scan, so they appear instantly during playback instead of being extracted on first use.
                            Image subtitles (PGS, VobSub) are unaffected — those are burned into the video when played.
                            Runs one file at a time and pauses while anything is streaming. Independent of thumbnail
                            generation.
                        </FieldHint>
                    </div>
                    <div>
                        <Checkbox
                            checked={serverSettings.autoEnableSubtitlesForForeignAudio}
                            onChange={v => setServerSettings({ ...serverSettings, autoEnableSubtitlesForForeignAudio: v })}
                            label="Turn on subtitles when the audio is in another language"
                        />
                        <FieldHint>
                            When a title's audio is in a language other than the Metadata Language set below, playback
                            starts with the full subtitles in your language instead of none, or a forced track when the
                            file has no full ones. Otherwise only forced subtitles turn on by themselves (never a track the
                            file just marks as default), and choosing a subtitle yourself always wins.
                        </FieldHint>
                    </div>
                    <div>
                        <button type="button" className="vora-btn-secondary" onClick={backfillSubtitles} disabled={subtitleBackfillQueued}>
                            {subtitleBackfillQueued ? 'Backfill queued' : 'Extract subtitles for existing media'}
                        </button>
                        <FieldHint>Walks every video library and extracts any subtitle that isn't cached yet, without needing a rescan.</FieldHint>
                    </div>
                </div>
            </SettingsCard>

            <SettingsCard title="General">
                <FieldLabel>Server Name</FieldLabel>
                <input
                    type="text"
                    value={serverSettings.serverName || ''}
                    onChange={e => setServerSettings({ ...serverSettings, serverName: e.target.value })}
                    className="vora-input max-w-md"
                    placeholder="Vora Server"
                />
                <FieldHint>The display name of this server across client applications.</FieldHint>
                <div className="mt-6">
                    <Checkbox
                        checked={serverSettings.lanDiscoveryEnabled ?? true}
                        onChange={v => setServerSettings({ ...serverSettings, lanDiscoveryEnabled: v })}
                        label="Let Vora apps on this network find the server"
                    />
                    <FieldHint>
                        A TV app signing in lists the Vora servers on its network, so nobody has to type an address.
                        The server answers those apps on UDP port 7360, and only apps on your own network. In Docker,
                        publish 7360/udp (or use host networking) for apps to find it. Apps can still be given the
                        address by hand when this is off.
                    </FieldHint>
                </div>
            </SettingsCard>

            <SettingsCard title="Metadata Language">
                <FieldLabel>Preferred Language</FieldLabel>
                <select
                    value={serverSettings.metadataLanguage || 'eng'}
                    onChange={e => setServerSettings({ ...serverSettings, metadataLanguage: e.target.value })}
                    className="vora-input w-56 cursor-pointer"
                >
                    {METADATA_LANGUAGES.map(([code, label]) => <option key={code} value={code}>{label}</option>)}
                </select>
                <FieldHint>Language used when fetching titles and descriptions from metadata providers (TMDB, TVDB). Titles fall back to their original language when no translation exists. Applies to newly scanned or refreshed items.</FieldHint>
            </SettingsCard>
            </>)}

            {subTab === 'transcoding' && (<>
            <SettingsCard title="Global Streaming Profile">
                <FieldLabel info="What Vora aims for when it picks which version and audio track to play. Client Preference gives the best quality and converts when the player can't handle it. Direct Stream Preference avoids converting, which is easiest on the server. Bitrate Preference stays under the bitrate limit, which helps on slow connections.">Transcoder Behavior Priority</FieldLabel>
                <select
                    value={serverSettings.streamingProfile || 0}
                    onChange={e => setServerSettings({ ...serverSettings, streamingProfile: parseInt(e.target.value, 10) })}
                    className="vora-input max-w-xl cursor-pointer"
                >
                    <option value={0}>Client Preference (the best each client can handle, or what the viewer picked, converting when needed)</option>
                    <option value={1}>Direct Stream Preference (the best that plays without converting)</option>
                    <option value={2}>Bitrate Preference (the best that fits the bitrate limit)</option>
                </select>
                <FieldHint>Determines how the server mathematically prioritizes video and audio tracks for clients.</FieldHint>
            </SettingsCard>

            <SettingsCard title="Transcoder">
                <div className="space-y-6">
                    <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                        <div>
                            <FieldLabel info="The balance between speed and picture quality when Vora converts video for playback. Automatic suits most servers. Higher quality looks better at the same size but works the CPU or GPU harder, and Make my CPU hurt can be too slow to keep up on a modest machine.">Transcode Quality</FieldLabel>
                            <select
                                value={serverSettings.transcodeQuality}
                                onChange={e => setServerSettings({ ...serverSettings, transcodeQuality: Number(e.target.value) })}
                                className="vora-input cursor-pointer"
                            >
                                <option value={0}>Automatic</option>
                                <option value={1}>Prefer higher speed encoding</option>
                                <option value={2}>Prefer higher quality encoding</option>
                                <option value={3}>Make my CPU hurt</option>
                            </select>
                        </div>
                        <div>
                            <FieldLabel info="How hard the CPU works when a finished DVR recording is converted. Slower presets make smaller files but take longer. Playback isn't affected.">Background x264 Preset</FieldLabel>
                            <select
                                value={serverSettings.backgroundX264Preset}
                                onChange={e => setServerSettings({ ...serverSettings, backgroundX264Preset: Number(e.target.value) })}
                                className="vora-input cursor-pointer"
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
                            </select>
                        </div>
                    </div>

                    <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                        <div>
                            <FieldLabel info="Where the pieces of a converted video are kept while it plays. Use a fast disk with several GB free. Vora clears the files itself, so don't point it at a folder that holds anything else.">Transcoder Temp Directory</FieldLabel>
                            <FolderPathInput
                                value={serverSettings.transcoderTempDirectory}
                                onChange={v => setServerSettings({ ...serverSettings, transcoderTempDirectory: v })}
                                placeholder="/transcode"
                                serverId={serverId}
                                modalTitle="Select transcoder temp directory"
                            />
                        </div>
                        <div>
                            <FieldLabel>Throttle Buffer (seconds)</FieldLabel>
                            <input
                                type="number"
                                min={0}
                                value={serverSettings.transcoderThrottleBuffer ?? 60}
                                onChange={e => setServerSettings({ ...serverSettings, transcoderThrottleBuffer: parseInt(e.target.value) || 0 })}
                                className="vora-input"
                            />
                            <FieldHint>
                                How far a transcode may run ahead of what the viewer has loaded before it pauses, so a paused or slow viewer does not keep the GPU and disk busy. It picks up again when the viewer is halfway back, or at once if they skip ahead. At least 30 seconds; 0 lets every transcode run to the end.
                            </FieldHint>
                        </div>
                    </div>

                    <div className="space-y-4 pt-4 border-t border-[var(--vora-border-subtle)]">
                        <HardwareAccelerationPicker
                            idPrefix="core-hw"
                            type={serverSettings.hardwareAccelerationType}
                            device={serverSettings.hardwareTranscodingDevice || 'Auto'}
                            hardware={hardware}
                            serverId={serverId}
                            onChange={(type, device) => setServerSettings({ ...serverSettings, hardwareAccelerationType: type, hardwareTranscodingDevice: device })}
                        />
                        <div className="flex flex-wrap gap-x-6 gap-y-3">
                            <Checkbox
                                checked={serverSettings.useHardwareAcceleration}
                                disabled={serverSettings.hardwareAccelerationType === 'Off'}
                                onChange={v => setServerSettings({ ...serverSettings, useHardwareAcceleration: v })}
                                label="Hardware decoding"
                                info="Lets the graphics card read the video, for playback and for finding intros and making thumbnails. This is the main switch: with it off, the card isn't used at all and the processor does everything."
                            />
                            <Checkbox
                                checked={serverSettings.useHardwareEncoding}
                                disabled={serverSettings.hardwareAccelerationType === 'Off'}
                                onChange={v => setServerSettings({ ...serverSettings, useHardwareEncoding: v })}
                                label="Hardware encoding"
                                info="Lets the graphics card also write the converted video, which is much faster than the processor. It needs Hardware decoding on."
                            />
                        </div>
                        <FieldHint>Auto tests NVIDIA, then Intel Quick Sync, then {windowsInstall ? 'AMD AMF' : 'VAAPI'}, and uses the first that works. If the GPU can't start a stream, Vora retries it on the CPU.</FieldHint>
                    </div>

                    <div className="grid grid-cols-1 md:grid-cols-2 gap-6">
                        <div>
                            <FieldLabel info="How many videos the graphics card may convert at the same time. Leave it on Unlimited unless your card struggles or its maker limits it.">Max GPU Transcodes</FieldLabel>
                            <select
                                value={serverSettings.maxGpuTranscodes}
                                onChange={e => setServerSettings({ ...serverSettings, maxGpuTranscodes: Number(e.target.value) })}
                                className="vora-input cursor-pointer"
                            >
                                <option value={0}>Unlimited</option>
                                {[...Array(20)].map((_, i) => <option key={i + 1} value={i + 1}>{i + 1}</option>)}
                            </select>
                        </div>
                        <div>
                            <FieldLabel info="How many videos the processor may convert at the same time. A lower number keeps the server responsive. Once both limits are reached, the next video that needs converting is refused.">Max CPU Transcodes</FieldLabel>
                            <select
                                value={serverSettings.maxCpuTranscodes}
                                onChange={e => setServerSettings({ ...serverSettings, maxCpuTranscodes: Number(e.target.value) })}
                                className="vora-input cursor-pointer"
                            >
                                <option value={0}>Unlimited</option>
                                {[...Array(20)].map((_, i) => <option key={i + 1} value={i + 1}>{i + 1}</option>)}
                            </select>
                        </div>
                    </div>

                    <FieldHint>
                        These count every video the server has to convert: a playback transcode, a live TV channel your player can't play as it is (antenna channels are usually MPEG-2), and a recording being converted. A GPU's encoder only runs so many at once. An encode uses the GPU while it is under its limit, then the CPU; past both it is refused, and a recording waits. Video that is copied doesn't count.
                    </FieldHint>

                    <div>
                        <FieldLabel>Live TV x264 Preset</FieldLabel>
                        <select
                            value={serverSettings.liveTvX264Preset}
                            onChange={e => setServerSettings({ ...serverSettings, liveTvX264Preset: Number(e.target.value) })}
                            className="vora-input max-w-xs cursor-pointer"
                        >
                            <option value={0}>Ultra Fast</option>
                            <option value={1}>Super Fast</option>
                            <option value={2}>Very Fast</option>
                            <option value={3}>Faster</option>
                            <option value={4}>Fast</option>
                        </select>
                        <FieldHint>
                            How hard the CPU works when it converts a live TV channel your player can't play. A faster preset uses less CPU (Super Fast about a fifth less than Very Fast, Ultra Fast about half) and makes a larger stream at the same quality, which matters over a slow connection. A GPU encode isn't affected.
                        </FieldHint>
                    </div>

                    <div className="pt-4 border-t border-[var(--vora-border-subtle)]">
                        <FieldLabel info="HEVC (H.265) makes smaller files than H.264 at the same quality, but not every player supports it. For playback it is only used to keep HDR in a converted video. It also decides whether converted DVR recordings are saved as HEVC. Never turns both off.">HEVC Video Encoding</FieldLabel>
                        <select
                            value={serverSettings.enableHevcEncoding}
                            onChange={e => setServerSettings({ ...serverSettings, enableHevcEncoding: Number(e.target.value) })}
                            className="vora-input max-w-md cursor-pointer"
                        >
                            <option value={0}>Never</option>
                            <option value={1}>HEVC sources only</option>
                            <option value={2}>Always available</option>
                        </select>
                    </div>

                    <div className="space-y-3 pt-4 border-t border-[var(--vora-border-subtle)]">
                        <Checkbox
                            checked={serverSettings.disableVideoTranscoding}
                            onChange={v => setServerSettings({ ...serverSettings, disableVideoTranscoding: v })}
                            label="Disable video stream transcoding"
                            info="Vora will never convert video, including live TV and recordings. It saves a weak server from heavy work, but a title that a player can't show as it is won't play there."
                        />
                        <Checkbox
                            checked={serverSettings.enableHdrToneMapping}
                            onChange={v => setServerSettings({ ...serverSettings, enableHdrToneMapping: v })}
                            label="Enable HDR tone mapping"
                            info="Corrects the colors when an HDR video is converted for a screen without HDR. With it off, those videos can look grey and washed out."
                        />
                        <div className="flex items-center gap-3 pt-1 pl-7">
                            <div className="flex w-44 items-center gap-1.5">
                                <label className="text-xs font-medium text-[var(--vora-text-secondary)]">Tonemapping algorithm</label>
                                <InfoTip label="Tonemapping algorithm">How bright HDR highlights are squeezed into a normal picture. Hable is a good default and keeps detail in bright areas. Mobius and Reinhard look a little brighter. Clip, Linear and Gamma are simpler and can lose highlights.</InfoTip>
                            </div>
                            <select
                                value={serverSettings.tonemappingAlgorithm || 'hable'}
                                onChange={e => setServerSettings({ ...serverSettings, tonemappingAlgorithm: e.target.value })}
                                disabled={!serverSettings.enableHdrToneMapping}
                                className="vora-input w-56 cursor-pointer disabled:opacity-50"
                            >
                                <option value="linear">Linear</option>
                                <option value="gamma">Gamma</option>
                                <option value="clip">Clip</option>
                                <option value="reinhard">Reinhard</option>
                                <option value="hable">Hable</option>
                                <option value="mobius">Mobius</option>
                            </select>
                        </div>
                        <Checkbox
                            checked={serverSettings.preserveHdrInTranscodes}
                            onChange={v => setServerSettings({ ...serverSettings, preserveHdrInTranscodes: v })}
                            label="Keep HDR when transcoding, for players that show it"
                        />
                        <FieldHint>
                            When a transcode is needed for size, bitrate or codec and the player shows HDR, Vora encodes 10-bit HEVC and keeps the HDR instead of tone-mapping to SDR. It needs a GPU that passes the 10-bit HEVC test and HEVC Video Encoding not set to Never.
                        </FieldHint>
                        <Checkbox
                            checked={serverSettings.convertDolbyVisionProfile7}
                            onChange={v => setServerSettings({ ...serverSettings, convertDolbyVisionProfile7: v })}
                            label="Convert Dolby Vision profile 7 to 8.1 for players that show 8.1"
                        />
                        <FieldHint>
                            Blu-ray rips carry Dolby Vision as profile 7, which most players can't decode; they show its HDR10 picture instead. For a player that shows Dolby Vision 8.1, Vora streams the video as it is and rewrites its Dolby Vision data as 8.1, dropping the enhancement layer, so the picture keeps its Dolby Vision. Nothing is re-encoded.
                        </FieldHint>
                        <Checkbox
                            checked={serverSettings.enableHevcOptimization}
                            onChange={v => setServerSettings({ ...serverSettings, enableHevcOptimization: v })}
                            label="Enable HEVC optimization"
                            info="Makes HEVC video smaller on an NVIDIA card, with a little less detail. It has no effect on other cards or on the processor."
                        />
                    </div>
                </div>
            </SettingsCard>
            </>)}


            {subTab === 'scanning' && (<>
            <SettingsCard title="Schedule Time Zone">
                <FieldLabel>Time Zone</FieldLabel>
                <select
                    value={serverSettings.scheduleTimeZone || ''}
                    onChange={e => setServerSettings({ ...serverSettings, scheduleTimeZone: e.target.value })}
                    className="vora-input max-w-md cursor-pointer"
                >
                    <option value="">{windowsInstall ? "Server default (this PC's time zone)" : 'Server default (container clock)'}</option>
                    {SCHEDULE_TIME_ZONES.map(tz => (
                        <option key={tz} value={tz}>{tz}</option>
                    ))}
                </select>
                {windowsInstall ? (
                <FieldHint>
                    Which clock every scheduled time below is read against — the nightly scan, intro/credit
                    detection, thumbnails, IPTV syncs and the poster overlay pass. The server default is this
                    PC's own time zone, from Windows' date and time settings.
                </FieldHint>
                ) : (
                <FieldHint>
                    Which clock every scheduled time below is read against — the nightly scan, intro/credit
                    detection, thumbnails, IPTV syncs and the poster overlay pass. Leave on the server default
                    only if the container's own clock is already your local time; a container has no time zone
                    unless one was given to it, so the default is <strong>UTC</strong> and "02:00" then means
                    2am UTC rather than 2am where you are. Setting <code>TZ</code> on the container does the
                    same job; this setting wins when both are present.
                </FieldHint>
                )}
            </SettingsCard>

            <SettingsCard
                title="Nightly Library Scan"
                headingControl={
                    <input
                        type="checkbox"
                        checked={serverSettings.enableNightlyScan}
                        onChange={e => setServerSettings({ ...serverSettings, enableNightlyScan: e.target.checked })}
                        className="w-4 h-4 accent-[var(--vora-accent-500)] cursor-pointer"
                    />
                }
            >
                <div className="pl-7">
                    <FieldLabel>Scheduled Time</FieldLabel>
                    <input
                        type="time"
                        value={serverSettings.nightlyScanTime}
                        onChange={e => setServerSettings({ ...serverSettings, nightlyScanTime: e.target.value })}
                        disabled={!serverSettings.enableNightlyScan}
                        className="vora-input w-auto disabled:opacity-50"
                    />
                    <FieldHint>Vora will scan folders and refresh metadata at this time each night.</FieldHint>
                </div>
            </SettingsCard>

            <SettingsCard title="Ignored Folders">
                <FieldLabel>Folder Names to Skip</FieldLabel>
                <textarea
                    value={(serverSettings.scanIgnoredFolders || []).join('\n')}
                    onChange={e => setServerSettings({ ...serverSettings, scanIgnoredFolders: e.target.value.split('\n') })}
                    rows={4}
                    className="vora-input w-full"
                    placeholder=".recycle"
                />
                <FieldHint>One folder name per line. Any folder in your media paths whose name matches (and everything inside it) is skipped during scanning — useful for recycle bins like .recycle or in-progress transcode folders. Matching is case-insensitive and applies to every library.</FieldHint>
            </SettingsCard>

            <SettingsCard
                title="Missing Media (Trash)"
                headingControl={
                    <input
                        type="checkbox"
                        checked={serverSettings.enableTrashAutoPurge}
                        onChange={e => setServerSettings({ ...serverSettings, enableTrashAutoPurge: e.target.checked })}
                        className="w-4 h-4 accent-[var(--vora-accent-500)] cursor-pointer"
                    />
                }
            >
                <div className="pl-7">
                    <FieldLabel>Auto-delete after (days)</FieldLabel>
                    <input
                        type="number"
                        min={1}
                        value={serverSettings.missingMediaRetentionDays}
                        onChange={e => setServerSettings({ ...serverSettings, missingMediaRetentionDays: parseInt(e.target.value) || 0 })}
                        disabled={!serverSettings.enableTrashAutoPurge}
                        className="vora-input w-auto disabled:opacity-50"
                    />
                    <FieldHint>
                        When a media file disappears (e.g. moved out for transcoding), the item is hidden and moved to Trash instead of being deleted, so watch progress and ratings are kept. If the file returns, the item is restored automatically. Items left in Trash longer than this are permanently deleted. Uncheck to keep missing items forever. Review them under Library → Media Trash.
                    </FieldHint>
                </div>
            </SettingsCard>

            <SettingsCard
                title="Resolve TVDB ids for movies & shows"
                headingControl={
                    <input
                        type="checkbox"
                        checked={serverSettings.resolveMovieTvdbIds}
                        onChange={e => setServerSettings({ ...serverSettings, resolveMovieTvdbIds: e.target.checked })}
                        className="w-4 h-4 accent-[var(--vora-accent-500)] cursor-pointer"
                    />
                }
            >
                <div className="pl-7">
                    <FieldHint>
                        Media from TMDB has no stored TVDB id, so the TVDB artwork provider can't contribute posters/backdrops. TV shows carry a TVDB id in TMDB's data, so they're filled in automatically during metadata refresh at no extra cost. Movies aren't cross-referenced by TMDB — when this is enabled, each movie missing an id is looked up on TVDB (by IMDb id, then title/year) and stored. Requires a configured TVDB provider; coverage is sparse for movies, so many won't resolve.
                    </FieldHint>
                    {serverSettings.resolveMovieTvdbIds && (
                        <div className="mt-4">
                            <button
                                type="button"
                                onClick={async () => {
                                    try {
                                        await libraryAdminService.resolveTvdbIds(serverId);
                                        showModal('Task queued', 'Resolving TVDB ids for movies and shows that are missing one — watch progress under Background Tasks.');
                                    } catch {
                                        showModal('Failed', 'Could not queue the TVDB id resolution.', true);
                                    }
                                }}
                                className="vora-button-secondary"
                            >
                                Resolve now for existing movies &amp; shows
                            </button>
                            <FieldHint>One-time backfill for items already in your library. New items get their id automatically on their first scan.</FieldHint>
                        </div>
                    )}
                </div>
            </SettingsCard>

            <SettingsCard title="Merge duplicate TV shows">
                <FieldHint>
                    If the same show was scanned into two entries (for example a 1080p and a 4K copy in separate folders), this consolidates them into one show. Each episode keeps every file version as a selectable quality, and watch progress and ratings from both copies are merged. Nothing on disk is deleted. Runs across all libraries in the background.
                </FieldHint>
                <div className="mt-4">
                    <button
                        type="button"
                        onClick={async () => {
                            try {
                                await libraryAdminService.mergeDuplicateShows(serverId);
                                showModal('Task queued', 'Merging duplicate TV shows — watch progress under Background Tasks.');
                            } catch {
                                showModal('Failed', 'Could not queue the duplicate-show merge.', true);
                            }
                        }}
                        className="vora-button-secondary"
                    >
                        Merge duplicate shows now
                    </button>
                </div>
            </SettingsCard>

            {scanners.length > 1 && (
                <SettingsCard title="Local Media Scanner Engine">
                    <FieldLabel>Active Scanner Plugin</FieldLabel>
                    <select
                        value={serverSettings.localMediaScannerProviderId}
                        onChange={e => setServerSettings({ ...serverSettings, localMediaScannerProviderId: e.target.value })}
                        className="vora-input max-w-md cursor-pointer"
                    >
                        {scanners.map(s => <option key={s.id} value={s.id}>{s.name}</option>)}
                    </select>
                    <FieldHint>Pick which plugin parses your raw files and folder structures.</FieldHint>
                </SettingsCard>
            )}
            </>)}


            {subTab === 'analysis' && (<>
            <SettingsCard title="Intro & Credit Detection">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>Trigger Condition</FieldLabel>
                        <select
                            value={serverSettings.runDetections}
                            onChange={e => setServerSettings({ ...serverSettings, runDetections: Number(e.target.value) })}
                            className="vora-input max-w-md cursor-pointer"
                        >
                            <option value={0}>Never run</option>
                            <option value={1}>On media addition only</option>
                            <option value={2}>On schedule only</option>
                            <option value={3}>On addition & schedule</option>
                        </select>
                        <FieldHint>Controls when Vora automatically detects intro and credit markers (analyzing audio and video). "Never run" means detection only happens when you click Analyze on a library or item. Scans and metadata refreshes will not trigger it.</FieldHint>
                    </div>
                    {(serverSettings.runDetections === 2 || serverSettings.runDetections === 3) && (
                        <div>
                            <FieldLabel info="The time of day the detection pass starts, in the server's time zone. Pick a time when nobody is watching, because it reads through every new file.">Scheduled Time</FieldLabel>
                            <input
                                type="time"
                                value={serverSettings.detectionScheduleTime}
                                onChange={e => setServerSettings({ ...serverSettings, detectionScheduleTime: e.target.value })}
                                className="vora-input w-auto"
                            />
                        </div>
                    )}
                </div>
            </SettingsCard>

            <SettingsCard title="Online Markers">
                <div className="space-y-4">
                    <p className="text-sm text-[var(--vora-text-secondary)]">
                        For libraries whose marker source is online. Marker providers such as TheIntroDB are set up on the Plugins page.
                    </p>
                    <div>
                        <FieldLabel>Daily sync time</FieldLabel>
                        <input
                            type="time"
                            value={serverSettings.onlineMarkersSyncTime}
                            onChange={e => setServerSettings({ ...serverSettings, onlineMarkersSyncTime: e.target.value })}
                            className="vora-input w-auto"
                        />
                        <FieldHint>When Sync Online Markers asks again about titles asked longer ago than the setting below, looks up any title not asked yet, then sends the markers you corrected by hand to providers that allow sharing. New titles are looked up as soon as they are scanned.</FieldHint>
                    </div>
                    <div>
                        <FieldLabel>Ask again after (days)</FieldLabel>
                        <input
                            type="number"
                            min={0}
                            max={365}
                            value={serverSettings.onlineMarkersRefreshDays}
                            onChange={e => setServerSettings({ ...serverSettings, onlineMarkersRefreshDays: Math.max(0, parseInt(e.target.value) || 0) })}
                            className="vora-input w-32"
                        />
                        <FieldHint>How long before the sync asks about a title again, to pick up corrected submissions. 0 asks only once.</FieldHint>
                    </div>
                </div>
            </SettingsCard>

            <SettingsCard title="Detection Tuning">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>Silence threshold offset (dB)</FieldLabel>
                        <input
                            type="number"
                            min={-40}
                            max={0}
                            value={serverSettings.silenceThresholdOffsetDb}
                            onChange={e => setServerSettings({ ...serverSettings, silenceThresholdOffsetDb: parseInt(e.target.value) || -12 })}
                            className="vora-input w-32"
                        />
                        <FieldHint>How many dB below the file's mean volume counts as silence. -12 dB is a balanced default. Lower values (-18, -24) catch quieter mixes; higher values (-6) only flag near-perfect silence.</FieldHint>
                    </div>
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <div>
                            <FieldLabel info="How long a quiet stretch in a movie must last to count as a possible start or end of the credits. Raise it if quiet scenes are mistaken for a break, lower it if real breaks are missed.">Min silence duration — movies (seconds)</FieldLabel>
                            <input
                                type="number"
                                min={0.2}
                                max={10}
                                step={0.1}
                                value={serverSettings.silenceMinDurationMovieSec}
                                onChange={e => setServerSettings({ ...serverSettings, silenceMinDurationMovieSec: parseFloat(e.target.value) || 1.5 })}
                                className="vora-input w-32"
                            />
                        </div>
                        <div>
                            <FieldLabel info="The same for TV episodes, where breaks around the intro and credits are shorter.">Min silence duration — episodes (seconds)</FieldLabel>
                            <input
                                type="number"
                                min={0.2}
                                max={10}
                                step={0.1}
                                value={serverSettings.silenceMinDurationEpisodeSec}
                                onChange={e => setServerSettings({ ...serverSettings, silenceMinDurationEpisodeSec: parseFloat(e.target.value) || 1.0 })}
                                className="vora-input w-32"
                            />
                        </div>
                    </div>
                    <div>
                        <FieldLabel>Min black-frame duration (seconds)</FieldLabel>
                        <input
                            type="number"
                            min={0.1}
                            max={10}
                            step={0.1}
                            value={serverSettings.blackFrameMinDurationSec}
                            onChange={e => setServerSettings({ ...serverSettings, blackFrameMinDurationSec: parseFloat(e.target.value) || 0.5 })}
                            className="vora-input w-32"
                        />
                        <FieldHint>Minimum length of solid black frames to count as a scene boundary. Combined with silence to locate intro/credit boundaries.</FieldHint>
                    </div>
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <div>
                            <FieldLabel>TV season cluster tolerance (seconds)</FieldLabel>
                            <input
                                type="number"
                                min={1}
                                max={60}
                                value={serverSettings.episodeIntroClusterToleranceSec}
                                onChange={e => setServerSettings({ ...serverSettings, episodeIntroClusterToleranceSec: parseInt(e.target.value) || 5 })}
                                className="vora-input w-32"
                            />
                            <FieldHint>±N seconds counts as the same intro/credits position across a season.</FieldHint>
                        </div>
                        <div>
                            <FieldLabel>TV season cluster min agreement (%)</FieldLabel>
                            <input
                                type="number"
                                min={50}
                                max={100}
                                value={serverSettings.episodeIntroClusterMinAgreementPct}
                                onChange={e => setServerSettings({ ...serverSettings, episodeIntroClusterMinAgreementPct: parseInt(e.target.value) || 70 })}
                                className="vora-input w-32"
                            />
                            <FieldHint>Episodes must agree within tolerance this often before the season median wins.</FieldHint>
                        </div>
                    </div>
                    <div>
                        <FieldLabel>Parallel items during Analyze</FieldLabel>
                        <input
                            type="number"
                            min={1}
                            max={16}
                            value={serverSettings.analyzeConcurrency}
                            onChange={e => setServerSettings({ ...serverSettings, analyzeConcurrency: parseInt(e.target.value) || 2 })}
                            className="vora-input w-32"
                        />
                        <FieldHint>How many media items an Analyze run decodes at once. Higher is faster but uses more CPU/GPU; raise it if you have hardware acceleration or spare cores.</FieldHint>
                    </div>
                    <div>
                        <Checkbox
                            checked={serverSettings.analyzeUseHardwareDecode}
                            onChange={v => setServerSettings({ ...serverSettings, analyzeUseHardwareDecode: v })}
                            label="Use hardware (GPU) decode for analysis"
                        />
                        <FieldHint>Only applies when hardware acceleration is enabled under Transcoding. Turn this off to keep analysis on the CPU and leave the GPU free for playback or other apps (e.g. Tdarr).</FieldHint>
                    </div>
                </div>
            </SettingsCard>
            </>)}

            {subTab === 'thumbnails' && (<>
            <SettingsCard title="Video Preview Thumbnails">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>Trigger Condition</FieldLabel>
                        <select
                            value={serverSettings.videoThumbnailGeneration}
                            onChange={e => setServerSettings({ ...serverSettings, videoThumbnailGeneration: Number(e.target.value) })}
                            className="vora-input max-w-md cursor-pointer"
                        >
                            <option value={0}>Never run</option>
                            <option value={1}>On media addition only</option>
                            <option value={2}>On schedule only</option>
                            <option value={3}>On addition & schedule</option>
                        </select>
                        <FieldHint>Controls when Vora automatically generates scrub-bar preview thumbnails. "Never run" means generation only happens when you click Regenerate on a library or item. Only libraries with "Enable video preview thumbnails" turned on are processed either way.</FieldHint>
                    </div>
                    {(serverSettings.videoThumbnailGeneration === 2 || serverSettings.videoThumbnailGeneration === 3) && (
                        <div>
                            <FieldLabel>Schedule Time</FieldLabel>
                            <input
                                type="time"
                                value={serverSettings.videoThumbnailScheduleTime}
                                onChange={e => setServerSettings({ ...serverSettings, videoThumbnailScheduleTime: e.target.value })}
                                className="vora-input w-40"
                            />
                            <FieldHint>Daily time the thumbnail generation pass runs.</FieldHint>
                        </div>
                    )}
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-3">
                        <div>
                            <FieldLabel>Interval (seconds)</FieldLabel>
                            <input
                                type="number"
                                min={2}
                                max={300}
                                value={serverSettings.videoThumbnailIntervalSeconds}
                                onChange={e => setServerSettings({ ...serverSettings, videoThumbnailIntervalSeconds: parseInt(e.target.value) || 10 })}
                                className="vora-input w-32"
                            />
                            <FieldHint>Seconds between captured frames. Lower = denser scrub-bar preview but bigger sprites.</FieldHint>
                        </div>
                        <div>
                            <FieldLabel info="How wide each preview picture is. Larger pictures are sharper but take more disk space.">Width (px)</FieldLabel>
                            <input
                                type="number"
                                min={80}
                                max={1280}
                                value={serverSettings.videoThumbnailWidth}
                                onChange={e => setServerSettings({ ...serverSettings, videoThumbnailWidth: parseInt(e.target.value) || 160 })}
                                className="vora-input w-32"
                            />
                        </div>
                        <div>
                            <FieldLabel info="How tall each preview picture is. Keep it in proportion to the width: 160 by 90 matches a widescreen video.">Height (px)</FieldLabel>
                            <input
                                type="number"
                                min={45}
                                max={720}
                                value={serverSettings.videoThumbnailHeight}
                                onChange={e => setServerSettings({ ...serverSettings, videoThumbnailHeight: parseInt(e.target.value) || 90 })}
                                className="vora-input w-32"
                            />
                        </div>
                    </div>
                    <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
                        <div>
                            <FieldLabel>Image Quality</FieldLabel>
                            <input
                                type="number"
                                min={2}
                                max={31}
                                value={serverSettings.videoThumbnailJpegQuality}
                                onChange={e => setServerSettings({ ...serverSettings, videoThumbnailJpegQuality: parseInt(e.target.value) || 9 })}
                                className="vora-input w-32"
                            />
                            <FieldHint>2 = best and largest, 31 = smallest. Thumbnails are saved as WebP at quality {webpQuality(serverSettings.videoThumbnailJpegQuality)} of 100. The default, 9 (WebP 76), looks the same as higher settings at scrub-bar size and keeps files small. Changing it makes every title's thumbnails again.</FieldHint>
                        </div>
                        <div>
                            <FieldLabel>Sprite Columns</FieldLabel>
                            <input
                                type="number"
                                min={1}
                                max={20}
                                value={serverSettings.videoThumbnailSpriteColumns}
                                onChange={e => setServerSettings({ ...serverSettings, videoThumbnailSpriteColumns: parseInt(e.target.value) || 10 })}
                                className="vora-input w-32"
                            />
                            <FieldHint>How many thumbnail tiles per row in the sprite sheet. Higher = wider sprites, fewer rows.</FieldHint>
                        </div>
                    </div>
                    <FieldHint>Changing any of these values invalidates existing sprites — the next scheduled pass regenerates affected items (locked items are skipped).</FieldHint>
                    <div>
                        <FieldLabel>Parallel items during generation</FieldLabel>
                        <input
                            type="number"
                            min={1}
                            max={16}
                            value={serverSettings.videoThumbnailConcurrency}
                            onChange={e => setServerSettings({ ...serverSettings, videoThumbnailConcurrency: parseInt(e.target.value) || 2 })}
                            className="vora-input w-32"
                        />
                        <FieldHint>How many videos generate thumbnails at once. Higher is faster but uses more CPU/GPU.</FieldHint>
                    </div>
                    <div>
                        <Checkbox
                            checked={serverSettings.videoThumbnailUseHardwareDecode}
                            onChange={v => setServerSettings({ ...serverSettings, videoThumbnailUseHardwareDecode: v })}
                            label="Use hardware (GPU) decode for thumbnails"
                        />
                        <FieldHint>Only applies when hardware acceleration is enabled under Transcoding. Turn this off to keep thumbnail generation on the CPU and leave the GPU free for playback or other apps (e.g. Tdarr).</FieldHint>
                    </div>
                </div>
            </SettingsCard>

            </>)}

            {subTab === 'general' && (<>
            <SettingsCard title="Live TV & Radio Health Check">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>Nightly Re-Check Time</FieldLabel>
                        <input
                            type="time"
                            value={serverSettings.iptvHealthCheckTime}
                            onChange={e => setServerSettings({ ...serverSettings, iptvHealthCheckTime: e.target.value })}
                            className="vora-input w-40"
                        />
                        <FieldHint>Daily time the channel health re-check runs. Only playlists with "Health-check channels" enabled are probed; dead channels are hidden from clients and recovered ones are automatically restored.</FieldHint>
                    </div>
                </div>
            </SettingsCard>
            </>)}

            {subTab === 'scanning' && (<>
            <SettingsCard title="Real-Time File Watcher">
                <div className="space-y-4">
                    <div>
                        <FieldLabel>Watcher Engine</FieldLabel>
                        <select
                            value={serverSettings.folderWatcherProviderId}
                            onChange={e => setServerSettings({ ...serverSettings, folderWatcherProviderId: e.target.value })}
                            className="vora-input max-w-md cursor-pointer"
                        >
                            <option value="native_watcher">Native OS Watcher (fast, local drives only)</option>
                            <option value="polling_watcher">Polling Watcher (universal, network/Docker safe)</option>
                        </select>
                        <FieldHint>Whichever you pick, each watched library is also checked when the watcher starts and once an hour for files changed under the same name, such as an upgrade copied over the old file or a new file behind a link.</FieldHint>
                    </div>
                    {serverSettings.folderWatcherProviderId === 'polling_watcher' && (
                        <div className="pt-2">
                            <FieldLabel>Polling Interval (seconds)</FieldLabel>
                            <input
                                type="number"
                                min={10}
                                value={serverSettings.folderWatcherPollingInterval}
                                onChange={e => setServerSettings({ ...serverSettings, folderWatcherPollingInterval: parseInt(e.target.value) || 30 })}
                                className="vora-input w-32"
                            />
                            <FieldHint>How often Vora lists the library folders for new, removed and replaced files. A replaced file is read again once it looks the same on two sweeps in a row, so a copy still in progress waits.</FieldHint>
                        </div>
                    )}
                </div>
            </SettingsCard>
            </>)}

            <button type="submit" disabled={isSaving} className="vora-button-primary">
                {isSaving ? 'Saving…' : 'Save Core Settings'}
            </button>
            </form>
        </div>
    );
}
