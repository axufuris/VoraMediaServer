import type { DownloadChoice, DownloadQuality } from '../../api/Downloads/downloadService';
import { prepareDownloads, type PreparedTarget } from '../../offline/downloadManager';
import { downloadSize } from './downloadLabels';

const BEST_FIRST: readonly DownloadQuality[] = ['Original', 'P1080', 'P720'];
const NAMES: Record<DownloadQuality, string> = { Original: 'Original', P1080: '1080p', P720: '720p' };

export interface QualityOption {
    quality: DownloadQuality;
    label: string;
    bytes: number;
    mayNotPlay: boolean;
}

export const canBeSaved = ({ prepared }: PreparedTarget): boolean =>
    prepared.status === 'Ready' || prepared.status === 'Preparing' || (prepared.status === 'NotPossible' && (prepared.choices?.length ?? 0) > 0);

function choiceFor({ prepared }: PreparedTarget, quality: DownloadQuality): DownloadChoice | null {
    const inOrder = [...prepared.choices ?? []].sort((a, b) => BEST_FIRST.indexOf(a.quality) - BEST_FIRST.indexOf(b.quality));
    return inOrder.findLast(choice => BEST_FIRST.indexOf(choice.quality) <= BEST_FIRST.indexOf(quality)) ?? inOrder[0] ?? null;
}

export function qualityOptions(chosen: PreparedTarget[]): QualityOption[] {
    const offered = BEST_FIRST.filter(quality => chosen.some(({ prepared }) => prepared.choices?.some(choice => choice.quality === quality)));
    return offered.map(quality => {
        const each = chosen.map(title => ({ title, choice: choiceFor(title, quality) }));
        const bytes = each.reduce((sum, { title, choice }) => sum + (choice?.sizeBytes ?? title.prepared.totalBytes ?? 0), 0);
        const isAbout = each.some(({ title, choice }) => choice?.isEstimate ?? (title.prepared.isEstimate || title.prepared.totalBytes === null));
        return { quality, label: `${NAMES[quality]} · ${isAbout ? 'about ' : ''}${downloadSize(bytes)}`, bytes, mayNotPlay: each.some(({ choice }) => choice?.playsHere === false) };
    });
}

export const usualQuality = (options: QualityOption[]): DownloadQuality => (options.find(option => !option.mayNotPlay) ?? options[0])?.quality ?? 'Original';

export async function prepareIn(chosen: PreparedTarget[], quality: DownloadQuality): Promise<PreparedTarget[]> {
    const asked = chosen.map(title => ({ title, wanted: choiceFor(title, quality)?.quality ?? 'Original' }));
    const asItIs = asked.filter(({ wanted }) => wanted === 'Original').map(({ title }) => title);
    const smaller = asked.filter(({ wanted }) => wanted !== 'Original').map(({ title, wanted }) => ({ ...title.target, quality: wanted }));
    return smaller.length > 0 ? [...asItIs, ...await prepareDownloads(smaller)] : asItIs;
}
