export type DynamicRangeKind = 'dv' | 'hdr10plus' | 'hdr10' | 'hlg' | 'sdr';

export interface DynamicRangeInfo {
    kind: DynamicRangeKind;
    label: string;
    short: string;
}

const SDR: DynamicRangeInfo = { kind: 'sdr', label: 'SDR', short: 'SDR' };

export function classifyDynamicRange(hdrType: string | null | undefined): DynamicRangeInfo {
    const h = (hdrType ?? '').toLowerCase();
    if (!h || h === 'none') return SDR;
    if (h.includes('dovi') || h.includes('dolby') || h.includes('vision')) {
        return { kind: 'dv', label: 'Dolby Vision', short: 'DV' };
    }
    if (h.includes('hdr10+') || h.includes('hdr10plus')) {
        return { kind: 'hdr10plus', label: 'HDR10+', short: 'HDR10+' };
    }
    if (h.includes('hdr') || h.includes('pq')) {
        return { kind: 'hdr10', label: 'HDR10', short: 'HDR10' };
    }
    if (h.includes('hlg')) {
        return { kind: 'hlg', label: 'HLG', short: 'HLG' };
    }
    return SDR;
}

export function isHdr(hdrType: string | null | undefined): boolean {
    return classifyDynamicRange(hdrType).kind !== 'sdr';
}

export function effectiveDynamicRange(
    sourceHdr: string | null | undefined,
    outputHdr: string | null | undefined,
    isTranscoding: boolean,
): string | null | undefined {
    return isTranscoding && outputHdr ? outputHdr : sourceHdr;
}
