import type { RequestApprovalMode } from '../../../api/Discovery/requestApprovalService';
import HealthBadge from '../Primitives/HealthBadge';
import { MODE_ORDER, MODE_TEXT } from './approvalText';
import ChoiceCard from '../Primitives/ChoiceCard';

interface ApprovalModePickerProps {
    value: RequestApprovalMode;
    recommended: RequestApprovalMode;
    recommendedReason?: string;
    onChange: (mode: RequestApprovalMode) => void;
}

export default function ApprovalModePicker({ value, recommended, recommendedReason, onChange }: ApprovalModePickerProps) {
    return (
        <div role="radiogroup" aria-label="Approval mode" className="grid grid-cols-4 gap-3 max-lg:grid-cols-2 max-md:grid-cols-1">
            {MODE_ORDER.map(mode => (
                <ChoiceCard
                    key={mode}
                    selected={value === mode}
                    onSelect={() => onChange(mode)}
                    title={MODE_TEXT[mode].label}
                    badge={mode === recommended && <HealthBadge tone="info" showDot={false}>Recommended</HealthBadge>}
                    description={(
                        <>
                            {MODE_TEXT[mode].description}
                            {mode === recommended && recommendedReason && <span className="mt-1.5 block text-[var(--vora-text-muted)]">{recommendedReason}</span>}
                        </>
                    )}
                />
            ))}
        </div>
    );
}
