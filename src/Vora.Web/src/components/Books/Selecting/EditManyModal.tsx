import { useId, useState } from 'react';
import Button from '../../Client/Primitives/Button';
import { TextField } from '../../Client/Primitives/Field';
import { Modal, ModalBody, ModalFooter, ModalHeader } from '../../Common/Modal';
import ReadingFieldInput from '../Editing/ReadingFieldInput';
import type { Draft } from '../Editing/readingFields';
import { applyToOne, sharedFields } from './manyEdits';
import type { ManyKind } from './SelectionBar';

interface EditManyModalProps {
    kind: ManyKind;
    count: number;
    onClose: () => void;
    onApply: (apply: (id: string, index: number, serverId?: string) => Promise<void>) => void;
}

const CHECKBOX = 'h-4 w-4 shrink-0 cursor-pointer accent-[var(--vora-accent-500)]';

export default function EditManyModal({ kind, count, onClose, onApply }: EditManyModalProps) {
    const baseId = useId();
    const [values, setValues] = useState<Draft>({});
    const [isNumbered, setIsNumbered] = useState(false);
    const [firstNumber, setFirstNumber] = useState('1');
    const namesSeries = (values.seriesName ?? '').trim() !== '';
    const number = Number(firstNumber);
    const isNumberWrong = namesSeries && isNumbered && (firstNumber.trim() === '' || !Number.isFinite(number) || number < 0);
    const nouns = kind === 'book' ? (count === 1 ? 'book' : 'books') : 'series';

    const use = (key: string, isUsed: boolean) => setValues(known => {
        if (isUsed) return { ...known, [key]: '' };
        return Object.fromEntries(Object.entries(known).filter(([each]) => each !== key));
    });

    return (
        <Modal isOpen onClose={onClose} size="2xl" label="Edit details">
            <ModalHeader title={`Edit ${count.toLocaleString()} ${nouns}`} subtitle="Tick what to change. It replaces what each of them has now, and is locked so scans and online sources leave it alone." onClose={onClose} />
            <ModalBody className="space-y-4">
                {sharedFields(kind).map(field => {
                    const isUsed = field.key in values;
                    const inputId = `${baseId}-${field.key}`;
                    return (
                        <div key={field.key} className="space-y-2">
                            <label className="flex w-fit cursor-pointer items-center gap-3 text-sm font-semibold" style={{ color: 'var(--vora-text-secondary)' }}>
                                <input type="checkbox" className={CHECKBOX} checked={isUsed} onChange={event => use(field.key, event.target.checked)} />
                                {field.label}
                            </label>
                            {isUsed && (
                                <div className="space-y-2 pl-7">
                                    <ReadingFieldInput id={inputId} label={`New value for ${field.label}`} field={field} value={values[field.key]} onChange={value => setValues(known => ({ ...known, [field.key]: value }))} />
                                    {field.shape === 'list' && <p className="m-0 text-xs" style={{ color: 'var(--vora-text-muted)' }}>One per line.</p>}
                                    {values[field.key].trim() === '' && <p className="m-0 text-xs" style={{ color: 'var(--vora-warning-text)' }}>Left empty, this is cleared on all of them.</p>}
                                    {field.key === 'seriesName' && namesSeries && (
                                        <div className="flex flex-wrap items-center gap-3 text-sm" style={{ color: 'var(--vora-text-secondary)' }}>
                                            <label className="flex cursor-pointer items-center gap-3">
                                                <input type="checkbox" className={CHECKBOX} checked={isNumbered} onChange={event => setIsNumbered(event.target.checked)} />
                                                Number them in the order shown, starting from
                                            </label>
                                            <TextField type="number" min={0} step="any" fieldSize="sm" aria-label="First number" className="w-24" value={firstNumber} disabled={!isNumbered} onChange={event => setFirstNumber(event.target.value)} />
                                        </div>
                                    )}
                                </div>
                            )}
                        </div>
                    );
                })}
            </ModalBody>
            <ModalFooter className="flex justify-end gap-3">
                <Button type="button" variant="secondary" onClick={onClose}>Cancel</Button>
                <Button
                    type="button"
                    variant="primary"
                    disabled={Object.keys(values).length === 0 || isNumberWrong}
                    onClick={() => onApply((id, index, serverId) => applyToOne(kind, { values, firstNumber: namesSeries && isNumbered ? number : null }, id, index, serverId))}
                >
                    Change {count.toLocaleString()} {nouns}
                </Button>
            </ModalFooter>
        </Modal>
    );
}
