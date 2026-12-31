const TONES: Record<string, string> = {
    GET: 'bg-[var(--vora-info-soft)] text-[var(--vora-info-text)]',
    DELETE: 'bg-[var(--vora-danger-soft)] text-[var(--vora-danger-text)]',
};

export default function MethodBadge({ method }: { method: string }) {
    return (
        <span className={`inline-flex w-14 shrink-0 justify-center rounded-sm py-0.5 font-mono text-[10px] font-bold ${TONES[method] ?? 'bg-[var(--vora-success-soft)] text-[var(--vora-success-text)]'}`}>
            {method}
        </span>
    );
}
