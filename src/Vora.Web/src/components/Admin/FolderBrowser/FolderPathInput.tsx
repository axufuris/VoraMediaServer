import { useState } from 'react';
import FolderBrowserModal from './FolderBrowserModal';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';

interface FolderPathInputProps {
    value: string;
    onChange: (value: string) => void;
    onBrowseSelect?: (path: string) => void;
    onEnter?: () => void;
    placeholder?: string;
    serverId?: string;
    className?: string;
    inputClassName?: string;
    disabled?: boolean;
    browseLabel?: string;
    modalTitle?: string;
}

export default function FolderPathInput({
    value,
    onChange,
    onBrowseSelect,
    onEnter,
    placeholder,
    serverId,
    className,
    inputClassName,
    disabled,
    browseLabel = 'Browse',
    modalTitle
}: FolderPathInputProps) {
    const [open, setOpen] = useState(false);

    return (
        <>
            <div className={`flex gap-2 ${className ?? ''}`}>
                <TextField
                    type="text"
                    value={value}
                    onChange={e => onChange(e.target.value)}
                    onKeyDown={(e) => { if (e.key === 'Enter' && onEnter) { onEnter(); } }}
                    placeholder={placeholder}
                    disabled={disabled}
                    className={`flex-1 font-mono ${inputClassName ?? ''}`}
                />
                <Button
                    type="button"
                    onClick={() => setOpen(true)}
                    disabled={disabled}
                    className="shrink-0"
                >
                    <FolderOpenIcon className="w-4 h-4" />
                    {browseLabel}
                </Button>
            </div>
            <FolderBrowserModal
                isOpen={open}
                onClose={() => setOpen(false)}
                onSelect={onBrowseSelect ?? onChange}
                initialPath={value || undefined}
                serverId={serverId}
                title={modalTitle}
            />
        </>
    );
}

function FolderOpenIcon({ className }: { className?: string }) {
    return (
        <svg className={className} fill="none" stroke="currentColor" viewBox="0 0 24 24">
            <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M3 7a2 2 0 012-2h4l2 2h8a2 2 0 012 2v8a2 2 0 01-2 2H5a2 2 0 01-2-2V7z" />
            <path strokeLinecap="round" strokeLinejoin="round" strokeWidth={2} d="M3 11h18" />
        </svg>
    );
}
