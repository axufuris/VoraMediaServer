import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import type { ApiScope } from '../../../../api/Integrations/integrationsService';
import { buttonClass } from '../../../Client/Primitives/controlClasses';
import { TAB_PAGES, tabPath } from '../../Shell/adminTabPages';
import Pill from '../Pill';
import { curlCommand, KEY_PLACEHOLDER, type ApiGroup } from './apiCalls';
import CodeBlock from './CodeBlock';
import DownloadApiDescription from './DownloadApiDescription';

interface GettingStartedProps {
    groups: ApiGroup[];
    scopes: ApiScope[];
    address: string;
    serverId?: string;
}

const HEADING = 'text-sm font-semibold text-[var(--vora-text-primary)]';
const TEXT = 'max-w-prose text-sm text-[var(--vora-text-secondary)]';
const FIRST_CALL = { method: 'GET', path: '/api/v1/server', inputs: [], body: null };

function Step({ number, title, children }: { number: number; title: string; children: ReactNode }) {
    return (
        <li className="flex gap-3">
            <span aria-hidden className="flex size-6 shrink-0 items-center justify-center rounded-full bg-[var(--vora-accent-soft)] text-xs font-bold text-[var(--vora-accent-text)]">{number}</span>
            <div className="min-w-0 flex-1 space-y-2">
                <h3 className={HEADING}>{title}</h3>
                {children}
            </div>
        </li>
    );
}

export default function GettingStarted({ groups, scopes, address, serverId }: GettingStartedProps) {
    const calls = groups.flatMap(group => group.calls);

    return (
        <div className="grid gap-8 @4xl:grid-cols-2 @[100rem]:grid-cols-3">
            <ol className="min-w-0 space-y-6">
                <Step number={1} title="Make a key">
                    <p className={TEXT}>Choose what the key may do and which profile it acts as. The key is shown once, so copy it then.</p>
                    <Link to={tabPath(TAB_PAGES.connections, 'api-keys', serverId)} className={buttonClass('primary', 'xs')}>Go to API Keys</Link>
                </Step>
                <Step number={2} title="Send it with every call">
                    <p className={TEXT}>Put the key in a header. A key in the address is not read.</p>
                    <CodeBlock label="Header" code={`X-Api-Key: ${KEY_PLACEHOLDER}`} wrap />
                </Step>
                <Step number={3} title="Try it">
                    <p className={TEXT}>This asks for the server's name and version, which any key may do. On Windows, run it in Command Prompt.</p>
                    <CodeBlock label="First call" code={curlCommand(FIRST_CALL, address)} wrap />
                </Step>
            </ol>

            <section aria-labelledby="api-permissions" className="min-w-0">
                <h3 id="api-permissions" className={HEADING}>What a key can be allowed to do</h3>
                <p className={`mt-1 ${TEXT}`}>These are the scopes you tick when you make a key.</p>
                <ul className="mt-1 divide-y divide-[var(--vora-border-subtle)]">
                    {scopes.map(scope => {
                        const count = calls.filter(call => call.scope === scope.id).length;
                        return (
                            <li key={scope.id} className="py-2.5">
                                <div className="flex flex-wrap items-center gap-x-2 gap-y-1">
                                    <span className="text-sm font-medium text-[var(--vora-text-primary)]">{scope.name}</span>
                                    <code className="font-mono text-xs text-[var(--vora-text-muted)]">{scope.id}</code>
                                    {scope.serverWide && <Pill tone="warn">Every account</Pill>}
                                    <span className="text-xs text-[var(--vora-text-muted)]">{count === 1 ? '1 call' : `${count} calls`}</span>
                                </div>
                                <p className={`mt-0.5 ${TEXT}`}>{scope.description}</p>
                            </li>
                        );
                    })}
                </ul>
            </section>

            <section aria-labelledby="api-good-to-know" className="min-w-0 space-y-4">
                <h3 id="api-good-to-know" className={HEADING}>Good to know</h3>
                <ul className={`list-disc space-y-2 pl-5 ${TEXT}`}>
                    <li>A key works with every call listed here, as long as it has the permission the call names. It works with nothing else on the server, and it is never an admin.</li>
                    <li>These calls keep working when Vora is updated.</li>
                    <li>A key sees the libraries and ratings its profile may open. Permissions marked <strong>Every account</strong> cover the whole server, whatever the profile.</li>
                    <li>Long lists come a page at a time. Send <code className="font-mono text-xs">offset</code> and <code className="font-mono text-xs">limit</code> (100 at most) until you have reached <code className="font-mono text-xs">total</code>.</li>
                    <li>Times are in UTC.</li>
                    <li>When a call is refused, the answer has an <code className="font-mono text-xs">error</code> or a <code className="font-mono text-xs">message</code> that says why.</li>
                    <li><strong>401</strong> means the key is missing, unknown, paused, expired or used from an address it doesn't allow. <strong>429</strong> means too many calls: a key can make 600 a minute.</li>
                </ul>
                <p className={TEXT}>
                    To have Vora tell your app when something happens, use <Link to={tabPath(TAB_PAGES.connections, 'outgoing-webhooks', serverId)} className="font-medium text-[var(--vora-accent-text)] underline">Outgoing Webhooks</Link> instead of asking again and again.
                </p>
                <div className="space-y-2">
                    <p className={TEXT}>Tools such as Postman can read the whole API from one file.</p>
                    <DownloadApiDescription serverId={serverId} />
                </div>
            </section>
        </div>
    );
}
