import type { RequestProgressVM } from '../../../api/Discovery/requestAdminService';

/** How far a sent request has got, in a few words. */
export function progressText({ stage, percent, have, wanted }: RequestProgressVM): string {
    const count = have != null && wanted != null && wanted > 1 ? `, ${have} of ${wanted} there` : '';
    switch (stage) {
        case 'NotRequested': return 'No longer on the request server';
        case 'Requested': return `Waiting to be searched for${count}`;
        case 'Searching': return `Looking for a copy${count}`;
        case 'Downloading': return `Downloading${percent != null ? ` ${Math.round(percent)}%` : ''}${count}`;
        case 'Importing': return `Downloaded, being imported${count}`;
        case 'NeedsAttention': return 'Needs attention';
        case 'Available': return 'Downloaded, waiting for Vora to scan it';
    }
}
