import { MARK_COLORS, markColorOn, tickColorOn, type MarkColor } from '../../reader/markColors';
import IconButton from '../Client/Primitives/IconButton';

interface MarkColorPickerProps {
    background: string;
    current?: MarkColor | null;
    labelFor: (color: MarkColor) => string;
    onPick: (color: MarkColor) => void;
}

export default function MarkColorPicker({ background, current, labelFor, onPick }: MarkColorPickerProps) {
    return (
        <div className="flex items-center">
            {MARK_COLORS.map(color => (
                <IconButton key={color} type="button" className="h-9 w-9" aria-label={labelFor(color)} title={labelFor(color)} aria-pressed={current === undefined ? undefined : current === color} onClick={() => onPick(color)}>
                    <span aria-hidden="true" className="flex h-5 w-5 items-center justify-center rounded-full border border-[var(--vora-text-muted)] text-xs font-bold" style={{ background: markColorOn(color, background), color: tickColorOn(background) }}>
                        {current === color && '✓'}
                    </span>
                </IconButton>
            ))}
        </div>
    );
}
