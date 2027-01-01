/** One line at the width it has in the open menu, so nothing wraps or moves while the menu opens and folds. */
export default function NavLabel({ text, isFolded }: { text: string; isFolded: boolean }) {
    return (
        <span
            className={`w-40 shrink-0 truncate transition-opacity duration-200 ${isFolded ? 'md:opacity-0' : ''}`}
            onPointerEnter={e => {
                const label = e.currentTarget;
                if (label.scrollWidth > label.clientWidth) label.title = text;
                else label.removeAttribute('title');
            }}
        >
            {text}
        </span>
    );
}
