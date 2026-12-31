import { completeCustomTemplate, findBuiltInTemplate } from '../../../theme/builtInClientTemplates';
import type { AdminTemplateVM } from '../../../api/System/clientTemplateService';
import ManifestCard, { type ManifestCardAction } from './ManifestCard';
import { sharingSummary } from './templateSharing';

export interface TemplateCardActions {
    onSetDefault: () => void;
    onEdit: () => void;
    onCopy: () => void;
    onShare: () => void;
    onExport: () => void;
    onDelete: () => void;
}

export default function TemplateCard({ item, isDefault, isBusy, ...on }: { item: AdminTemplateVM; isDefault: boolean; isBusy: boolean } & TemplateCardActions) {
    const { template, canEdit, sharing, warnings, manifest } = item;
    const edit: ManifestCardAction[] = canEdit ? [{ label: 'Edit', onClick: on.onEdit }] : [];
    const own: ManifestCardAction[] = template.isBuiltIn ? [] : [{ label: 'Share', onClick: on.onShare }, { label: 'Export', onClick: on.onExport }];
    const remove: ManifestCardAction[] = canEdit ? [{ label: 'Delete', onClick: on.onDelete, isDanger: true }] : [];

    return (
        <ManifestCard
            template={template}
            colors={manifest ? completeCustomTemplate(manifest, '') : findBuiltInTemplate(template.id)}
            warnings={warnings}
            note={template.isBuiltIn ? undefined : (
                <>
                    {sharingSummary(sharing)}
                    {isDefault && !sharing.everyone && ' Everyone else gets Vora Cinema. Share it with everyone, or set another default.'}
                </>
            )}
            actions={[...edit, { label: 'Copy', onClick: on.onCopy }, ...own, ...remove]}
            isDefault={isDefault}
            defaultLabel="Server default"
            isBusy={isBusy}
            onSetDefault={on.onSetDefault}
        />
    );
}
