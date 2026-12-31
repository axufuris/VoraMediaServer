import { useState } from 'react';
import { copyText } from '../../../../utils/copyText';
import Button from '../../../Client/Primitives/Button';

interface CodeBlockProps {
    label: string;
    code: string;
    /** Breaks long lines instead of scrolling sideways. */
    wrap?: boolean;
}

export default function CodeBlock({ label, code, wrap = false }: CodeBlockProps) {
    const [copied, setCopied] = useState<string | null>(null);
    const isCopied = copied === code;

    const copy = async () => {
        if (await copyText(code)) setCopied(code);
    };

    return (
        <div className="min-w-0">
            <div className="mb-1.5 flex items-center justify-between gap-3">
                <span className="text-xs font-semibold text-[var(--vora-text-secondary)]">{label}</span>
                <Button type="button" onClick={copy} size="xs" aria-label={isCopied ? `${label}: copied` : `${label}: copy`}>
                    {isCopied ? 'Copied' : 'Copy'}
                </Button>
            </div>
            <pre className={`rounded-md border border-[var(--vora-border-subtle)] bg-[var(--vora-bg-sunken)] p-3 font-mono text-xs leading-relaxed text-[var(--vora-text-primary)] ${wrap ? 'whitespace-pre-wrap [overflow-wrap:anywhere]' : 'overflow-x-auto'}`}>
                <code>{code}</code>
            </pre>
        </div>
    );
}
