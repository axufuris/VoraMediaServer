import Tabs from '../../Client/Primitives/Tabs';

interface FeatureTab {
    key: string;
    label: string;
}

interface FeatureTabsProps {
    tabs: FeatureTab[];
    activeKey: string;
    onChange: (key: string) => void;
    className?: string;
}

export default function FeatureTabs({ tabs, activeKey, onChange, className }: FeatureTabsProps) {
    return <Tabs tabs={tabs} active={activeKey} onChange={onChange} className={`mb-6 ${className ?? ''}`.trim()} />;
}
