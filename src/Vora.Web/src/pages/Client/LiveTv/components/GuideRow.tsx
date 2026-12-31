import { memo, type MouseEvent } from 'react';
import { type IptvChannelVM } from '../../../../api/Iptv/iptvAdminService';
import { type IptvProgramDto } from '../../../../api/Iptv/iptvClientService';
import { type IptvRecordingSessionVM } from '../../../../api/Iptv/dvrService';
import { HOURS_TO_SHOW, PX_PER_MINUTE } from '../guideConstants';
import { serverTimeMs } from '../../../../utils/serverTime';
import { secureImageUrl } from '../../../../utils/secureImageUrl';

export type CleanedProgram = IptvProgramDto & { _safeStart: number, _safeEnd: number };

interface GuideRowProps {
    channel: IptvChannelVM;
    cleanPrograms: CleanedProgram[];
    timelineStart: Date;
    timelineEnd: Date;
    nowMs: number;
    recordingSessions: IptvRecordingSessionVM[];
    isCurrentlyPlaying: boolean;
    isFavorite: boolean;
    onPlay: (channel: IptvChannelVM, program?: IptvProgramDto) => void;
    onHover: (channel: IptvChannelVM, program: IptvProgramDto | null) => void;
    onRightClick: (e: MouseEvent, channelId: string) => void;
    onProgramContextMenu: (channel: IptvChannelVM, program: IptvProgramDto) => void;
    hasReminder?: (program: IptvProgramDto) => boolean;
}

// Memoized: the guide redraws as it scrolls and as the pointer moves, and a row
// holds a tile for every programme in view.
export default memo(function GuideRow({
    channel,
    cleanPrograms,
    timelineStart,
    timelineEnd,
    nowMs,
    recordingSessions,
    isCurrentlyPlaying,
    isFavorite,
    onPlay,
    onHover,
    onRightClick,
    onProgramContextMenu,
    hasReminder,
}: GuideRowProps) {
    const currentProgram = cleanPrograms.find(p => p._safeStart <= nowMs && p._safeEnd > nowMs);

    return (
        <div
            onContextMenu={(e) => onRightClick(e, channel.externalChannelId)}
            className="vora-guide-row group flex h-[80px] transition-colors"
            style={{
                background: isCurrentlyPlaying ? 'var(--vora-accent-soft)' : 'transparent',
                borderBottom: '1px solid var(--vora-border-subtle)',
            }}
        >
            <div
                onClick={() => onPlay(channel, currentProgram)}
                onMouseEnter={() => onHover(channel, currentProgram || null)}
                className="vora-guide-channel sticky left-0 z-20 flex w-64 shrink-0 cursor-pointer items-center gap-3 p-3 transition-colors max-md:w-[88px] max-md:flex-col max-md:justify-center max-md:gap-1 max-md:p-2"
                style={{
                    background: isCurrentlyPlaying ? 'var(--vora-bg-raised)' : 'var(--vora-bg-surface)',
                    borderLeft: `3px solid ${isCurrentlyPlaying ? 'var(--vora-accent-500)' : 'transparent'}`,
                    borderRight: '1px solid var(--vora-border-subtle)',
                }}
            >
                <div
                    className="relative flex h-14 w-14 shrink-0 items-center justify-center overflow-hidden rounded-full max-md:h-10 max-md:w-10"
                    style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}
                >
                    {channel.logoUrl ? (
                        <img src={secureImageUrl(channel.logoUrl)} alt="" className="max-h-[78%] max-w-[78%] object-contain" />
                    ) : (
                        <span className="text-[9px]" style={{ color: 'var(--vora-text-disabled)' }}>No logo</span>
                    )}
                </div>
                <div className="min-w-0 flex-1 max-md:w-full max-md:flex-none">
                    <div className="flex items-center justify-between gap-1.5 max-md:justify-center">
                        {/* The favourite mark leads the name: inside the round logo
                            the circle cut it off. */}
                        {isFavorite && (
                            <svg width="12" height="12" viewBox="0 0 20 20" fill="currentColor" role="img" aria-label="Favorite" className="shrink-0" style={{ color: 'var(--vora-accent-500)' }}>
                                <path fillRule="evenodd" d="M3.172 5.172a4 4 0 015.656 0L10 6.343l1.172-1.171a4 4 0 115.656 5.656L10 17.657l-6.828-6.829a4 4 0 010-5.656z" clipRule="evenodd" />
                            </svg>
                        )}
                        <h3
                            className="m-0 min-w-0 flex-1 truncate text-sm font-semibold max-md:line-clamp-2 max-md:flex-initial max-md:whitespace-normal max-md:text-center max-md:text-[11px] max-md:leading-tight"
                            style={{ color: isCurrentlyPlaying ? 'var(--vora-accent-text)' : 'var(--vora-text-primary)' }}
                        >
                            {channel.channelNumber && (
                                <span className="mr-1.5 font-medium tabular-nums" style={{ color: 'var(--vora-text-muted)' }}>{channel.channelNumber}</span>
                            )}
                            <wbr className="md:hidden" />
                            {channel.name}
                        </h3>
                        {channel.resolution && channel.resolution !== 'Unknown' && (
                            <span
                                className="shrink-0 rounded px-1.5 py-0.5 text-[9px] font-bold max-md:hidden"
                                style={{ background: 'var(--vora-accent-soft)', color: 'var(--vora-accent-text)' }}
                            >
                                {channel.resolution}
                            </span>
                        )}
                    </div>
                    <div className="mt-0.5 flex items-center gap-2 max-md:hidden">
                        {channel.playlistName && (
                            <span
                                className="shrink-0 truncate rounded px-1 py-0.5 text-[9px] font-medium"
                                style={{ maxWidth: '50%', background: 'var(--vora-bg-sunken)', color: 'var(--vora-text-muted)', border: '1px solid var(--vora-border-subtle)' }}
                                title={`Source: ${channel.playlistName}`}
                            >
                                {channel.playlistName}
                            </span>
                        )}
                        {channel.countryCode && channel.countryCode !== 'Unknown' && (
                            <span className="text-[9px] font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>
                                {channel.countryCode}
                            </span>
                        )}
                        {channel.groupTitle && (
                            <span className="truncate text-[10px] font-medium uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>
                                {channel.groupTitle.replace(/;/g, ' • ')}
                            </span>
                        )}
                    </div>
                </div>
            </div>

            <div className="relative isolate flex-1 overflow-hidden" style={{ width: `${HOURS_TO_SHOW * 60 * PX_PER_MINUTE}px` }}>
                {cleanPrograms.map(program => {
                    const start = new Date(program._safeStart);
                    const end = new Date(program._safeEnd);
                    if (end <= timelineStart || start >= timelineEnd) return null;

                    const startDiffMins = (start.getTime() - timelineStart.getTime()) / 60000;
                    const durationMins = (end.getTime() - start.getTime()) / 60000;
                    let left = startDiffMins * PX_PER_MINUTE;
                    let width = durationMins * PX_PER_MINUTE;

                    if (left < 0) { width += left; left = 0; }
                    if (width <= 0 || isNaN(width) || isNaN(left)) return null;

                    const isPlayingNow = program._safeStart <= nowMs && program._safeEnd > nowMs;
                    const isRestricted = program.title === "Restricted Content";

                    const isScheduled = recordingSessions.some(s => {
                        if (s.status !== 'Pending' && s.status !== 'Recording') return false;

                        if (s.externalProgramId && s.externalProgramId === program.id) return true;

                        if (s.title !== program.title || s.schedule?.channel?.name !== channel.name) return false;

                        const sStart = serverTimeMs(s.startTime);
                        const sEnd = serverTimeMs(s.endTime);
                        const pStart = new Date(program._safeStart).getTime();
                        const pEnd = new Date(program._safeEnd).getTime();

                        const overlapStart = Math.max(sStart, pStart);
                        const overlapEnd = Math.min(sEnd, pEnd);

                        return (overlapEnd - overlapStart) > 360000;
                    });

                    const isActivePlayback = isCurrentlyPlaying && isPlayingNow;

                    let tileBg: string;
                    let tileBorder: string;
                    let tileShadow: string;
                    let tileZ: number;
                    if (isActivePlayback) {
                        tileBg = 'var(--vora-accent-soft)';
                        tileBorder = 'var(--vora-accent-500)';
                        tileShadow = '0 0 14px color-mix(in srgb, var(--vora-accent-500) 35%, transparent)';
                        tileZ = 20;
                    } else if (isPlayingNow) {
                        tileBg = 'var(--vora-bg-raised)';
                        tileBorder = 'var(--vora-border-strong)';
                        tileShadow = 'var(--vora-shadow-sm)';
                        tileZ = 10;
                    } else {
                        tileBg = 'var(--vora-bg-surface)';
                        tileBorder = 'var(--vora-border-subtle)';
                        tileShadow = 'none';
                        tileZ = 0;
                    }
                    if (isScheduled) {
                        tileBorder = 'var(--vora-danger-500)';
                    }

                    return (
                        <div
                            key={program.id}
                            onClick={(e) => {
                                e.stopPropagation();
                                onPlay(channel, program);
                            }}
                            onContextMenu={(e) => {
                                e.preventDefault();
                                e.stopPropagation();
                                onProgramContextMenu(channel, program);
                            }}
                            onMouseEnter={() => onHover(channel, program)}
                            className={`vora-guide-tile absolute bottom-1 top-1 cursor-pointer overflow-hidden transition-all duration-200 ${isRestricted ? 'opacity-50 grayscale' : ''}`}
                            style={{
                                left: `${left}px`,
                                width: `${width}px`,
                                background: tileBg,
                                border: `1px solid ${tileBorder}`,
                                borderRadius: 'var(--vora-radius-md)',
                                boxShadow: tileShadow,
                                zIndex: tileZ,
                            }}
                        >
                            <div className="flex h-full flex-col justify-center p-2">
                                <div className="flex items-center gap-1.5">
                                    {isScheduled && (
                                        <span
                                            className="h-2 w-2 shrink-0 rounded-full"
                                            style={{
                                                background: 'var(--vora-danger-500)',
                                                boxShadow: '0 0 6px color-mix(in srgb, var(--vora-danger-500) 70%, transparent)',
                                            }}
                                        />
                                    )}
                                    {hasReminder?.(program) && (
                                        <svg
                                            className="h-3.5 w-3.5 shrink-0"
                                            viewBox="0 0 24 24"
                                            fill="none"
                                            stroke="currentColor"
                                            strokeWidth="2.5"
                                            strokeLinecap="round"
                                            strokeLinejoin="round"
                                            style={{ color: 'var(--vora-accent-text)' }}
                                            role="img"
                                            aria-label="Reminder set"
                                        >
                                            <path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9" />
                                            <path d="M13.73 21a2 2 0 0 1-3.46 0" />
                                        </svg>
                                    )}
                                    <h4
                                        className="m-0 truncate text-sm font-semibold"
                                        style={{ color: isPlayingNow || isActivePlayback ? 'var(--vora-text-primary)' : 'var(--vora-text-secondary)' }}
                                    >
                                        {program.title}
                                    </h4>
                                </div>
                            </div>
                        </div>
                    );
                })}
            </div>
        </div>
    );
});
