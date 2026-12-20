import type { RequestApprovalMode } from '../../../api/Discovery/requestApprovalService';
import HealthBadge from '../Primitives/HealthBadge';
import { MODE_ORDER, MODE_TEXT } from './approvalText';

interface ApprovalModePickerProps {
    value: RequestApprovalMode;
    recommended: RequestApprovalMode;
    recommendedReason?: string;
    onChange: (mode: RequestApprovalMode) => void;
}

export default function ApprovalModePicker({ value, recommended, recommendedReason, onChange }: ApprovalModePickerProps) {
    return (
        <div role="radiogroup" aria-label="Approval mode" className="grid grid-cols-4 gap-3 max-lg:grid-cols-2 max-md:grid-cols-1">
            {MODE_ORDER.map(mode => {
                const selected = value === mode;
                return (
                    <button
                        key={mode}
                        type="button"
                        role="radio"
                        aria-checked={selected}
                        onClick={() => onChange(mode)}
                        className={`flex cursor-pointer flex-col items-start gap-1.5 rounded-[var(--vora-radius-md)] border p-4 text-left transition-colors ${selected
                            ? 'border-[var(--vora-accent-500)] bg-[color-mix(in_srgb,var(--vora-accent-500)_10%,transparent)]'
                            : 'border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] hover:border-[var(--vora-border-strong)]'}`}
                    >
                        <span className="flex w-full items-center justify-between gap-2">
                            <span className="text-sm font-semibold text-[var(--vora-text-primary)]">{MODE_TEXT[mode].label}</span>
                            {mode === recommended && <HealthBadge tone="info" showDot={false}>Recommended</HealthBadge>}
                        </span>
                        <span className="text-xs text-[var(--vora-text-secondary)]">{MODE_TEXT[mode].description}</span>
                        {mode === recommended && recommendedReason && (
                            <span className="text-xs text-[var(--vora-text-muted)]">{recommendedReason}</span>
                        )}
                    </button>
                );
            })}
        </div>
    );
}
