import type { RequestApprovalRules, RequestApprovalSettings } from '../../../api/Discovery/requestApprovalService';
import ConnectionSwitch from '../ExternalConnections/ConnectionSwitch';
import ApprovalRulesEditor from './ApprovalRulesEditor';
import { copyRules } from './approvalText';

interface AccountApprovalRulesProps {
    settings: RequestApprovalSettings;
    customRules: RequestApprovalRules | null;
    onChange: (rules: RequestApprovalRules | null) => void;
}

// Conditional approval for one account: the server's rules, or rules of its own that
// start as a copy of the server's.
export default function AccountApprovalRules({ settings, customRules, onChange }: AccountApprovalRulesProps) {
    return (
        <div className="space-y-4">
            <ConnectionSwitch
                id="account-custom-approval-rules"
                label="Give this account its own approval rules"
                description={customRules ? 'These rules replace the server\'s for this account.' : 'Off: this account uses the server\'s approval rules.'}
                checked={customRules !== null}
                onChange={on => onChange(on ? copyRules(settings.rules) : null)}
            />
            {customRules && (
                <ApprovalRulesEditor idPrefix="account-approval" rules={customRules} settings={settings} onChange={onChange} />
            )}
        </div>
    );
}
