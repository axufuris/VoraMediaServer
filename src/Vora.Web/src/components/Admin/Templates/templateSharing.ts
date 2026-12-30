import type { TemplateSharing } from '../../../api/System/clientTemplateService';

const count = (amount: number, one: string) => `${amount} ${one}${amount === 1 ? '' : 's'}`;

export function sharingSummary({ everyone, accountIds, profileIds }: TemplateSharing): string {
    if (everyone) return 'Shared with everyone.';
    const parts = [
        accountIds.length > 0 ? count(accountIds.length, 'account') : null,
        profileIds.length > 0 ? count(profileIds.length, 'profile') : null,
    ].filter(Boolean);
    return parts.length > 0 ? `Shared with ${parts.join(' and ')}.` : 'Only admins can use it.';
}
