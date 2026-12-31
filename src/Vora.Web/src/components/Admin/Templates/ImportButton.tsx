import { useRef } from 'react';
import Button from '../../Client/Primitives/Button';

/** Picks the zip of an exported template or theme. */
export default function ImportButton({ label, disabled, onPick }: { label: string; disabled: boolean; onPick: (file: File) => void }) {
    const input = useRef<HTMLInputElement>(null);
    return (
        <>
            <Button type="button" onClick={() => input.current?.click()} disabled={disabled}>Import</Button>
            <input
                ref={input}
                type="file"
                accept=".zip,application/zip"
                aria-label={label}
                hidden
                onChange={e => {
                    const file = e.target.files?.[0];
                    e.target.value = '';
                    if (file) onPick(file);
                }}
            />
        </>
    );
}
