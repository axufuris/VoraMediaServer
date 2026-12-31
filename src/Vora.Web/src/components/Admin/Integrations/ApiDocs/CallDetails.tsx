import type { ApiScope } from '../../../../api/Integrations/integrationsService';
import Pill from '../Pill';
import { curlCommand, type ApiCall } from './apiCalls';
import CodeBlock from './CodeBlock';
import FieldList from './FieldList';
import MethodBadge from './MethodBadge';

interface CallDetailsProps {
    call: ApiCall;
    scopes: ApiScope[];
    address: string;
}

const HEADING = 'text-sm font-semibold text-[var(--vora-text-primary)]';
const NOTE = 'mt-1 text-sm text-[var(--vora-text-secondary)]';

/** 401 and 429 are the same on every call, so Getting started explains them once. */
const SAID_ONCE = ['401', '429'];

export default function CallDetails({ call, scopes, address }: CallDetailsProps) {
    const scope = scopes.find(item => item.id === call.scope);
    const takesNothing = call.inputs.length === 0 && !call.body;

    return (
        <div className="space-y-6">
            <div className="flex flex-wrap items-center gap-x-3 gap-y-2">
                <MethodBadge method={call.method} />
                <code className="font-mono text-sm text-[var(--vora-text-primary)] [overflow-wrap:anywhere]">{call.path}</code>
            </div>
            <p className="max-w-prose text-sm text-[var(--vora-text-secondary)]">{call.description}</p>
            <p className="flex flex-wrap items-center gap-2 text-sm text-[var(--vora-text-secondary)]">
                {call.scope
                    ? <>The key needs the permission <Pill tone="accent" title={call.scope}>{scope?.name ?? call.scope}</Pill></>
                    : 'Any key can make this call.'}
                {scope?.serverWide && <Pill tone="warn">Every account</Pill>}
            </p>

            <div className="grid gap-8 @4xl:grid-cols-2 @[100rem]:grid-cols-3">
                <div className="min-w-0 space-y-6">
                    <section aria-labelledby="call-send">
                        <h3 id="call-send" className={HEADING}>What to send</h3>
                        {takesNothing && <p className={NOTE}>Nothing but the key.</p>}
                        {call.inputs.length > 0 && <FieldList label="What to send" fields={call.inputs} />}
                        {call.body && (
                            <>
                                <p className={NOTE}>{call.body.required ? 'As JSON in the body:' : 'As JSON in the body, if you want to:'}</p>
                                <FieldList label="What to send in the body" fields={call.body.fields} />
                            </>
                        )}
                    </section>
                    <section aria-labelledby="call-results">
                        <h3 id="call-results" className={HEADING}>What can happen</h3>
                        <ul className="mt-2 space-y-2">
                            {call.answers.filter(answer => !SAID_ONCE.includes(answer.code)).map(answer => (
                                <li key={answer.code} className="flex gap-3 text-sm text-[var(--vora-text-secondary)]">
                                    <code className={`shrink-0 font-mono text-xs font-semibold leading-5 ${answer.code.startsWith('2') ? 'text-[var(--vora-success-text)]' : 'text-[var(--vora-danger-text)]'}`}>{answer.code}</code>
                                    <span className="max-w-prose">{answer.description}</span>
                                </li>
                            ))}
                        </ul>
                    </section>
                </div>

                <section aria-label="Example" className="min-w-0 space-y-4 @4xl:max-[100rem]:row-span-2">
                    <h3 className={HEADING}>Example</h3>
                    <CodeBlock label="Call" code={curlCommand(call, address)} wrap />
                    {call.answerExample !== undefined && <CodeBlock label="Answer" code={JSON.stringify(call.answerExample, null, 2)} />}
                </section>

                {call.answerFields.length > 0 && (
                    <section aria-labelledby="call-answer" className="min-w-0">
                        <h3 id="call-answer" className={HEADING}>What the answer holds</h3>
                        {call.answerIsList && <p className={NOTE}>A list. Each entry holds:</p>}
                        <FieldList label="What the answer holds" fields={call.answerFields} openFields={['items']} />
                    </section>
                )}
            </div>
        </div>
    );
}
