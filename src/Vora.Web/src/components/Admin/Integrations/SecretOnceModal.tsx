import { useState, type ReactNode } from 'react';
import { copyText } from '../../../utils/copyText';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../../Common/Modal';
import { FieldLabel } from '../../../pages/Admin/SetupGuide/SetupParts';
import { FOCUS_FILL, FOCUS_FILL_PRIMARY } from '../ExternalConnections/libraryUpdates';

interface SecretOnceModalProps {
    title: string;
    subtitle?: string;
    label: string;
    noun: string;
    secret: string;
    children?: ReactNode;
    onClose: () => void;
}

export default function SecretOnceModal({ title, subtitle, label, noun, secret, children, onClose }: SecretOnceModalProps) {
    const [copied, setCopied] = useState(false);

    const copy = async () => {
        setCopied(await copyText(secret));
    };

    return (
        <Modal isOpen onClose={onClose} size="xl" surface="light" zIndex="z-[210]" cardClassName="flex flex-col max-h-[90vh] max-md:max-h-[calc(100dvh-2rem)]">
            <ModalHeader title={title} subtitle={subtitle} onClose={onClose} surface="light" closeClassName={`rounded-md px-2 ${FOCUS_FILL}`} />
            <ModalBody className="min-h-0 space-y-4 max-md:p-4">
                <p role="status" className="rounded-[var(--vora-radius-md)] border border-[var(--vora-warning-text)] bg-[var(--vora-warning-soft)] p-3 text-sm font-semibold text-[var(--vora-warning-text)]">
                    You won't see this {noun} again. Copy it now and keep it somewhere safe.
                </p>
                <div>
                    <FieldLabel htmlFor="secret-once">{label}</FieldLabel>
                    <div className="flex items-center gap-2 max-md:flex-wrap">
                        <input
                            id="secret-once"
                            type="text"
                            readOnly
                            autoComplete="off"
                            spellCheck={false}
                            value={secret}
                            onFocus={e => e.currentTarget.select()}
                            className="vora-input min-w-0 flex-1 font-mono text-xs max-md:basis-full"
                        />
                        <button
                            type="button"
                            onClick={copy}
                            aria-label={copied ? `${label} copied` : `Copy ${noun}`}
                            className={`vora-button-secondary shrink-0 cursor-pointer text-xs ${FOCUS_FILL}`}
                        >
                            {copied ? 'Copied' : 'Copy'}
                        </button>
                    </div>
                </div>
                {children}
            </ModalBody>
            <ModalFooter className="flex justify-end gap-2 max-md:p-4">
                <button type="button" onClick={onClose} className={`vora-button-primary cursor-pointer ${FOCUS_FILL_PRIMARY}`}>Done</button>
            </ModalFooter>
        </Modal>
    );
}
