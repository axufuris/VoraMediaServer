function AiMark() {
    return (
        <svg
            role="img"
            aria-label="Made by AI"
            viewBox="0 0 24 24"
            fill="currentColor"
            className="shrink-0"
            style={{ width: '0.8em', height: '0.8em', color: 'var(--vora-text-muted)' }}
        >
            <title>Made by AI</title>
            <path d="M10 4q1.2 7.8 8 9q-6.8 1.2-8 9q-1.2-7.8-8-9q6.8-1.2 8-9z" />
            <path d="M19 1q.5 3 3 3.5q-2.5.5-3 3.5q-.5-3-3-3.5q2.5-.5 3-3.5z" />
        </svg>
    );
}

export default function RecommendationTitle({ title, isAi }: { title: string; isAi?: boolean }) {
    if (!isAi) return title;
    return (
        <span className="flex min-w-0 items-center gap-2">
            <span className="truncate">{title}</span>
            <AiMark />
        </span>
    );
}
