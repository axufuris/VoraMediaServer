import { Link, useParams } from 'react-router-dom';
import FeatureToggle from '../../../components/Admin/Features/FeatureToggle';
import PageHeader from '../../../components/Admin/Primitives/PageHeader';
import { resolveAdminPath } from '../../../components/Admin/Shell/adminNavData';

export default function ReleaseCalendarPage() {
    const { serverId } = useParams<{ serverId?: string }>();
    const requestServersHref = resolveAdminPath('/admin/requests/servers', serverId);

    return (
        <div data-vora-page="">
            <PageHeader
                title="Release Calendar"
                description="Movies and episodes that are coming out soon."
            />

            <div className="px-8 max-md:px-4 pt-6 pb-10 max-w-6xl mx-auto">
                <FeatureToggle
                    featureKey="releaseCalendar"
                    label="Enable Release Calendar"
                    description="Shows people a calendar of what is coming out. When it is off, the calendar is gone from every app."
                    serverId={serverId}
                />

                <section className="vora-card p-6">
                    <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">Where the dates come from</h2>
                    <p className="mt-1 text-sm text-[var(--vora-text-secondary)]">
                        Radarr and Sonarr servers with <span className="font-semibold">Use for Release Calendar</span> ticked, under{' '}
                        <Link to={requestServersHref} className="text-[var(--vora-accent-text)] hover:underline">Requests → Radarr &amp; Sonarr</Link>.
                        A server can be there for the calendar only. Turn a source on or off under{' '}
                        <Link to={resolveAdminPath('/admin/plugins', serverId)} className="text-[var(--vora-accent-text)] hover:underline">Plugins</Link>.
                    </p>
                </section>
            </div>
        </div>
    );
}
