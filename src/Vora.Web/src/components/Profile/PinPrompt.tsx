import type { SyntheticEvent } from 'react';
import Button from '../Client/Primitives/Button';
import { TextField } from '../Client/Primitives/Field';

interface PinPromptProps {
    message: string;
    pin: string;
    problem: string | null;
    onPinChange: (pin: string) => void;
    onSubmit: (event: SyntheticEvent) => void;
    onCancel: () => void;
}

export default function PinPrompt({ message, pin, problem, onPinChange, onSubmit, onCancel }: PinPromptProps) {
    return (
        <div
            className="vora-scrim fixed inset-0 flex items-center justify-center z-[200] p-4 backdrop-blur-sm"
        >
            <div
                role="dialog"
                aria-modal="true"
                aria-label="Profile Lock"
                className="vora-panel shadow-[var(--vora-shadow-overlay)] rounded-[var(--vora-shape-dialog)] p-8 max-w-sm w-full text-center"
            >
                <h2 className="text-xl font-bold mb-2" style={{ color: 'var(--vora-text-primary)' }}>Profile Lock</h2>
                <p className="text-sm mb-6" style={{ color: 'var(--vora-text-muted)' }}>{message}</p>

                <form onSubmit={onSubmit}>
                    <TextField
                        autoFocus type="password" pattern="[0-9]*" inputMode="numeric" maxLength={4}
                        value={pin} onChange={e => onPinChange(e.target.value)}
                        className="w-full text-center text-2xl tracking-widest"
                        style={problem ? { borderColor: 'var(--vora-danger-500)' } : undefined}
                        placeholder="••••"
                    />
                    {problem && <p role="alert" className="text-xs mt-2 font-medium" style={{ color: 'var(--vora-danger-text)' }}>{problem}</p>}
                    <div className="flex gap-3 mt-8">
                        <Button variant="secondary" type="button" onClick={onCancel} className="flex-1">Cancel</Button>
                        <Button variant="primary" type="submit" className="flex-1">Enter</Button>
                    </div>
                </form>
            </div>
        </div>
    );
}
