import type { ReactNode } from 'react';
import type { PluginVM } from '../../../api/System/pluginAdminService';
import HealthBadge from '../../../components/Admin/Primitives/HealthBadge';
import { CardHeading, SetupCard } from './SetupParts';

export default function BuiltInSource({ plugin, title, subtitle, children }: { plugin?: PluginVM; title: string; subtitle: string; children?: ReactNode }) {
    if (!plugin) return null;
    return (
        <SetupCard>
            <CardHeading title={title} subtitle={subtitle} badges={plugin.isEnabled ? <HealthBadge tone="ok">On</HealthBadge> : <HealthBadge tone="neutral" showDot={false}>Off</HealthBadge>} />
            <p className="text-[13px] text-[var(--vora-text-secondary)]">{plugin.isEnabled ? 'Already working, no key needed.' : 'Turned off in Plugins. Turn it back on there to use it.'}</p>
            {plugin.isEnabled && children}
        </SetupCard>
    );
}
