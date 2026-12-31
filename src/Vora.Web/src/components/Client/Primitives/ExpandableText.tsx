import { useCallback, useId, useLayoutEffect, useRef, useState, type CSSProperties } from 'react';
import Button from './Button';

interface ExpandableTextProps {
    text: string;
    // How many lines show until the viewer asks for the rest.
    lines: number;
    // The text's own look (size, leading, width); the button sits under it.
    className?: string;
    style?: CSSProperties;
    // Holds the room for that many lines and for the button, so a page that
    // swaps the text (a season's selected episode) does not move below it.
    reserveSpace?: boolean;
    'data-testid'?: string;
}

// Long text cut to a few lines, with a Show more / Show less button under it
// only when something is cut off. Never open it on hover: a touch screen and a
// keyboard have no hover, and the page moves under the pointer.
export default function ExpandableText(props: ExpandableTextProps) {
    // Another text starts closed again.
    return <Expandable key={props.text} {...props} />;
}

function Expandable({ text, lines, className, style, reserveSpace, 'data-testid': testId }: ExpandableTextProps) {
    const [expanded, setExpanded] = useState(false);
    const [overflows, setOverflows] = useState(false);
    const textRef = useRef<HTMLParagraphElement>(null);
    const textId = useId();

    const measure = useCallback(() => {
        const node = textRef.current;
        // Open, nothing is cut off; whether it would be is asked again on closing.
        if (node && !expanded) setOverflows(node.scrollHeight > node.clientHeight + 1);
    }, [expanded]);

    useLayoutEffect(() => {
        measure();
        const node = textRef.current;
        if (!node || typeof ResizeObserver === 'undefined') return;
        const observer = new ResizeObserver(measure);
        observer.observe(node);
        return () => observer.disconnect();
    }, [measure, lines, className]);

    return (
        <div className="min-w-0">
            <p
                ref={textRef}
                id={textId}
                data-testid={testId}
                className={`m-0 ${className ?? ''}`}
                style={{
                    ...style,
                    ...(expanded ? undefined : {
                        display: '-webkit-box', WebkitLineClamp: lines, WebkitBoxOrient: 'vertical', overflow: 'hidden',
                    }),
                    ...(reserveSpace ? { minHeight: `${lines}lh` } : undefined),
                }}
            >
                {text}
            </p>
            {(overflows || reserveSpace) && (
                <div className={`mt-2 ${reserveSpace ? 'min-h-8' : ''}`}>
                    {overflows && (
                        <Button
                            type="button"
                            size="xs"
                            aria-expanded={expanded}
                            aria-controls={textId}
                            onClick={() => setExpanded(open => !open)}
                        >
                            {expanded ? 'Show less' : 'Show more'}
                        </Button>
                    )}
                </div>
            )}
        </div>
    );
}
