export default function CoverageStat({ label, value, warn = false }: { label: string, value: string, warn?: boolean }) {
    return (
        <div className="rounded-md p-3" style={{ background: 'var(--vora-bg-sunken)', border: '1px solid var(--vora-border-subtle)' }}>
            <div className="text-xs font-semibold uppercase tracking-wider" style={{ color: 'var(--vora-text-muted)' }}>{label}</div>
            <div className="mt-1 text-sm font-semibold" style={{ color: warn ? 'var(--vora-danger-text)' : 'var(--vora-text-primary)' }}>{value}</div>
        </div>
    );
}
