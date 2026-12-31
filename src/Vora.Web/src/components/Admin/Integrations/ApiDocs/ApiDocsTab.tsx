import { useEffect, useMemo, useRef, useState } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import type { ApiDescription } from '../../../../api/Integrations/apiDescription';
import { integrationsService, type ApiScope } from '../../../../api/Integrations/integrationsService';
import { buttonClass } from '../../../Client/Primitives/controlClasses';
import EmptyState from '../../Primitives/EmptyState';
import { serverAddress } from '../integrations';
import { readApiGroups, searchApiGroups } from './apiCalls';
import CallDetails from './CallDetails';
import CallList from './CallList';
import GettingStarted from './GettingStarted';

const START = 'start';

interface ApiDocsTabProps {
    serverId?: string;
}

export default function ApiDocsTab({ serverId }: ApiDocsTabProps) {
    const [description, setDescription] = useState<ApiDescription | null>(null);
    const [scopes, setScopes] = useState<ApiScope[]>([]);
    const [failed, setFailed] = useState(false);
    const [attempt, setAttempt] = useState(0);
    const [search, setSearch] = useState('');
    const [scope, setScope] = useState('');
    const [params] = useSearchParams();
    const detailsRef = useRef<HTMLElement>(null);
    const headingRef = useRef<HTMLHeadingElement>(null);
    const shownRef = useRef<string | null>(null);

    useEffect(() => {
        let cancelled = false;
        integrationsService.getApiDescription(serverId)
            .then(result => { if (!cancelled) setDescription(result); })
            .catch(() => { if (!cancelled) setFailed(true); });
        integrationsService.getApiScopes(serverId)
            .then(result => { if (!cancelled) setScopes(result); })
            .catch(() => { if (!cancelled) setScopes([]); });
        return () => { cancelled = true; };
    }, [serverId, attempt]);

    const groups = useMemo(() => description ? readApiGroups(description) : [], [description]);
    const found = useMemo(() => searchApiGroups(groups, search, scope), [groups, search, scope]);
    const asked = params.get('call');
    const call = groups.flatMap(group => group.calls).find(item => item.id === asked);
    const isChosen = call !== undefined || asked === START;
    const shown = call?.id ?? START;
    const isLoaded = description !== null;

    useEffect(() => {
        if (!isLoaded) return;
        const before = shownRef.current;
        shownRef.current = isChosen ? shown : '';
        if (before === null || !isChosen || before === shown) return;
        detailsRef.current?.scrollIntoView({ block: 'start' });
        headingRef.current?.focus({ preventScroll: true });
    }, [isLoaded, isChosen, shown]);

    if (failed) {
        return (
            <EmptyState
                title="The API documentation could not be loaded"
                actionLabel="Try again"
                onAction={() => {
                    setFailed(false);
                    setAttempt(count => count + 1);
                }}
            />
        );
    }
    if (!isLoaded) return <div className="vora-skeleton h-96" />;

    return (
        <div className="@container">
            <div className="grid items-start gap-6 @4xl:grid-cols-[21rem_minmax(0,1fr)]">
                <div className={`min-w-0 @4xl:sticky @4xl:top-42 @4xl:max-h-[calc(100dvh-15.5rem)] ${isChosen ? '@max-4xl:hidden' : ''}`}>
                    <CallList groups={found} scopes={scopes} selected={shown} startId={START} search={search} scope={scope} onSearch={setSearch} onScope={setScope} />
                </div>
                <section ref={detailsRef} aria-labelledby="api-docs-title" className={`vora-card min-w-0 scroll-mt-42 p-6 max-md:scroll-mt-4 max-md:p-4 ${isChosen ? '' : '@max-4xl:hidden'}`}>
                    <Link to={{ search: '' }} className={`${buttonClass('secondary', 'xs')} mb-4 @4xl:hidden`}>All calls</Link>
                    <h2 id="api-docs-title" ref={headingRef} tabIndex={-1} className="mb-4 text-xl font-semibold text-[var(--vora-text-primary)] outline-none">
                        {call?.summary ?? 'Getting started'}
                    </h2>
                    <div className="@container">
                        {call
                            ? <CallDetails key={call.id} call={call} scopes={scopes} address={serverAddress(serverId)} />
                            : <GettingStarted groups={groups} scopes={scopes} address={serverAddress(serverId)} serverId={serverId} />}
                    </div>
                </section>
            </div>
        </div>
    );
}
