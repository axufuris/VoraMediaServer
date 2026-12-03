import type { IptvProgramDto } from '../../../api/Iptv/iptvClientService';
import type { IptvChannelVM } from '../../../api/Iptv/iptvAdminService';

interface LiveTvInfoPanelProps {
    activeProgram: IptvProgramDto | undefined;
    channel?: IptvChannelVM | null;
    providerName?: string;
    pictureSize?: { width: number; height: number } | null;
    formatTime: (dateStr: string) => string;
}

function Row({ label, value }: { label: string, value: React.ReactNode }) {
    return (
        <div className="flex items-start justify-between gap-3">
            <span className="text-sm" style={{ color: 'var(--vora-text-muted)' }}>{label}</span>
            <span className="max-w-[200px] truncate text-right text-sm font-medium" style={{ color: 'var(--vora-text-primary)' }}>{value}</span>
        </div>
    );
}

const BROADCAST_QUALITY: Record<string, string> = { HD: 'HD broadcast', SD: 'SD broadcast' };

export default function LiveTvInfoPanel({ activeProgram, channel, providerName, pictureSize, formatTime }: LiveTvInfoPanelProps) {
    const channelLabel = channel ? [channel.channelNumber, channel.name].filter(Boolean).join(' ') : null;
    const quality = channel?.resolution && channel.resolution !== 'Unknown'
        ? BROADCAST_QUALITY[channel.resolution] ?? channel.resolution
        : null;

    return (
        <div
            className="pointer-events-auto absolute right-8 top-24 z-40 w-full max-w-sm rounded-2xl p-5 text-left backdrop-blur-md"
            style={{
                background: 'color-mix(in srgb, var(--vora-bg-canvas) 78%, transparent)',
                border: '1px solid color-mix(in srgb, var(--vora-text-primary) 16%, transparent)',
                boxShadow: 'var(--vora-shadow-overlay)',
                color: 'var(--vora-text-primary)',
            }}
        >
            <h3 className="m-0 mb-4 pb-2 text-base font-semibold" style={{ borderBottom: '1px solid color-mix(in srgb, var(--vora-text-primary) 14%, transparent)' }}>Stream info</h3>
            <div className="space-y-3">
                {channelLabel && <Row label="Channel" value={channelLabel} />}
                <Row label="Current program" value={activeProgram?.title || 'Live TV'} />
                {activeProgram && (
                    <Row label="Time" value={`${formatTime(activeProgram.startTime)} – ${formatTime(activeProgram.endTime)}`} />
                )}
                {quality && <Row label="Quality" value={quality} />}
                {pictureSize && pictureSize.width > 0 && pictureSize.height > 0 && (
                    <Row label="Picture" value={`${pictureSize.width} × ${pictureSize.height}`} />
                )}
                {providerName && <Row label="Provider" value={providerName} />}
                <Row label="Stream type" value="Timeshifted HLS" />
            </div>
        </div>
    );
}
