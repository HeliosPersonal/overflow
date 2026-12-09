'use client';

import type {ComponentProps, ReactNode} from 'react';
import clsx from 'clsx';
import {CloseButton, Description, FieldError, Input, InputGroup, Label, TextArea, TextField} from '@heroui/react';

/**
 * Labelled text field built from HeroUI v3 primitives (TextField + Label + Input/TextArea +
 * Description + FieldError). v3 has no all-in-one `<Input label errorMessage />`, so every form
 * in the app goes through these two wrappers.
 *
 * Native `onChange`, `ref`, `name`, `onBlur` etc. land on the underlying <input>, so
 * react-hook-form's `{...register('x')}` spread works unchanged. Use `value` + `onValueChange`
 * (string) for controlled usage.
 */

type FieldChrome = {
    label?: ReactNode;
    description?: ReactNode;
    errorMessage?: ReactNode;
    isInvalid?: boolean;
    isRequired?: boolean;
    isDisabled?: boolean;
    /** Classes for the TextField root (width, margin, …). */
    className?: string;
    /** Classes for the <input>/<textarea> element. */
    inputClassName?: string;
    labelClassName?: string;
    'aria-label'?: string;
    value?: string;
    onValueChange?: (value: string) => void;
    startContent?: ReactNode;
    endContent?: ReactNode;
    isClearable?: boolean;
    onClear?: () => void;
    /** Set when the field sits directly on the page canvas (not inside a card): lifts the fill. */
    onCanvas?: boolean;
};

type NativeInputProps = Omit<ComponentProps<'input'>, 'className' | 'value' | 'size' | 'disabled' | 'required' | 'aria-label'>;
type NativeTextAreaProps = Omit<ComponentProps<'textarea'>, 'className' | 'value' | 'disabled' | 'required' | 'aria-label'>;

export type TextInputProps = FieldChrome & NativeInputProps;
export type TextAreaFieldProps = Omit<FieldChrome, 'startContent' | 'endContent' | 'isClearable' | 'onClear'> &
    NativeTextAreaProps;

function FieldShell({
    label, description, errorMessage, isInvalid, isRequired, isDisabled, className, labelClassName,
    value, onValueChange, children, 'aria-label': ariaLabel, onCanvas,
}: FieldChrome & {children: ReactNode}) {
    return (
        <TextField
            fullWidth
            className={clsx(className, onCanvas && 'field-on-canvas')}
            aria-label={label ? undefined : ariaLabel}
            isInvalid={isInvalid}
            isRequired={isRequired}
            isDisabled={isDisabled}
            value={value}
            onChange={onValueChange}
        >
            {label && <Label className={labelClassName}>{label}</Label>}
            {children}
            {description && <Description>{description}</Description>}
            {errorMessage && <FieldError>{errorMessage}</FieldError>}
        </TextField>
    );
}

export function TextInput(props: TextInputProps) {
    const {
        label, description, errorMessage, isInvalid, isRequired, isDisabled, className, inputClassName,
        labelClassName, value, onValueChange, startContent, endContent, isClearable, onClear, onCanvas,
        'aria-label': ariaLabel, ...inputProps
    } = props;
    const showClear = isClearable && !!value;
    const hasAffix = !!startContent || !!endContent || isClearable;

    return (
        <FieldShell {...{label, description, errorMessage, isInvalid, isRequired, isDisabled, className,
            labelClassName, value, onValueChange, onCanvas,
            'aria-label': ariaLabel ?? inputProps.placeholder}}>
            {hasAffix ? (
                <InputGroup fullWidth>
                    {startContent && <InputGroup.Prefix>{startContent}</InputGroup.Prefix>}
                    <InputGroup.Input className={inputClassName} {...inputProps} />
                    {(endContent || showClear) && (
                        <InputGroup.Suffix>
                            {endContent}
                            {showClear && <CloseButton aria-label="Clear" onPress={onClear}/>}
                        </InputGroup.Suffix>
                    )}
                </InputGroup>
            ) : (
                <Input fullWidth className={inputClassName} {...inputProps} />
            )}
        </FieldShell>
    );
}

export function TextAreaField(props: TextAreaFieldProps) {
    const {
        label, description, errorMessage, isInvalid, isRequired, isDisabled, className, inputClassName,
        labelClassName, value, onValueChange, onCanvas, 'aria-label': ariaLabel, ...areaProps
    } = props;

    return (
        <FieldShell {...{label, description, errorMessage, isInvalid, isRequired, isDisabled, className,
            labelClassName, value, onValueChange, onCanvas,
            'aria-label': ariaLabel ?? areaProps.placeholder}}>
            <TextArea fullWidth className={inputClassName} {...areaProps} />
        </FieldShell>
    );
}
