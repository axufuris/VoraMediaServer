import type { InputHTMLAttributes, Ref, SelectHTMLAttributes, TextareaHTMLAttributes } from 'react';
import { fieldClass, type FieldSize } from './controlClasses';

interface FieldOptions<T> {
    fieldSize?: FieldSize;
    invalid?: boolean;
    ref?: Ref<T>;
}

export type TextFieldProps = InputHTMLAttributes<HTMLInputElement> & FieldOptions<HTMLInputElement>;
export type TextAreaProps = TextareaHTMLAttributes<HTMLTextAreaElement> & FieldOptions<HTMLTextAreaElement>;
export type SelectFieldProps = SelectHTMLAttributes<HTMLSelectElement> & FieldOptions<HTMLSelectElement>;

/** Anything typed into one line: text, numbers, dates, passwords. */
export function TextField({ fieldSize, invalid, className, ...rest }: TextFieldProps) {
    return <input {...rest} aria-invalid={invalid || undefined} className={fieldClass(fieldSize, className)} />;
}

export function TextArea({ fieldSize, invalid, className, ...rest }: TextAreaProps) {
    return <textarea {...rest} aria-invalid={invalid || undefined} className={fieldClass(fieldSize, className)} />;
}

export function SelectField({ fieldSize, invalid, className, ...rest }: SelectFieldProps) {
    return <select {...rest} aria-invalid={invalid || undefined} className={fieldClass(fieldSize, className)} />;
}
