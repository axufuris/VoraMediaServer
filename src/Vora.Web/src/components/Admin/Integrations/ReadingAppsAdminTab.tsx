import { Link } from 'react-router-dom';
import FeatureToggle from '../Features/FeatureToggle';
import { resolveAdminPath } from '../Shell/adminNavData';

export default function ReadingAppsAdminTab({ serverId }: { serverId?: string }) {
    return (
        <>
            <FeatureToggle
                featureKey="readerApps"
                label="Allow reading apps"
                description="Lets apps such as KOReader browse books and comics over OPDS and keep a reader's place in step with Vora. Each profile makes its own keys under Settings, and a key sees only what that profile may open. When this is off, every key stops working."
                serverId={serverId}
            />

            <section className="vora-card p-6">
                <h2 className="text-base font-semibold text-[var(--vora-text-primary)]">Who can download files</h2>
                <p className="mt-1 text-sm text-[var(--vora-text-secondary)]">
                    Reading apps download e-books whole, so the catalog lists them only for accounts with <span className="font-semibold">Allow book downloads</span>, which is off until you turn it on under{' '}
                    <Link to={resolveAdminPath('/admin/users', serverId)} className="text-[var(--vora-accent-text)] hover:underline">Users</Link>.
                    Comics can be read page by page without it.
                </p>
            </section>
        </>
    );
}
