import SwitchRow from '../Primitives/SwitchRow';

interface ConnectionSwitchProps {
    id: string;
    label: string;
    description?: string;
    checked: boolean;
    onChange: (next: boolean) => void;
}

export default function ConnectionSwitch(props: ConnectionSwitchProps) {
    return <SwitchRow {...props} className="rounded-[var(--vora-shape-field)] border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-3" />;
}
