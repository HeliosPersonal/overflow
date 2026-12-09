'use client';

import type {ComponentProps} from 'react';
import clsx from 'clsx';
import {FieldError, Label, ListBox, Select} from '@heroui/react';

type SelectValue = ComponentProps<typeof Select>['value'];
type SelectKey = NonNullable<SelectValue> extends readonly (infer K)[] | infer K ? K : never;

export type SelectOption = {id: string; label: string};

type Common = {
    options: SelectOption[];
    label?: string;
    'aria-label'?: string;
    placeholder?: string;
    className?: string;
    isInvalid?: boolean;
    errorMessage?: string;
    onBlur?: () => void;
    /** Set when the field sits directly on the page canvas (not inside a card): lifts the fill. */
    onCanvas?: boolean;
};

type Single = Common & {
    selectionMode?: 'single';
    value: string;
    onChange: (value: string) => void;
};

type Multiple = Common & {
    selectionMode: 'multiple';
    value: string[];
    onChange: (value: string[]) => void;
};

export type SelectFieldProps = Single | Multiple;

/** Labelled HeroUI v3 Select (trigger + popover + list box) driven by a flat `options` array. */
export function SelectField(props: SelectFieldProps) {
    const {options, label, placeholder, className, isInvalid, errorMessage, onBlur, onCanvas} = props;
    const isMultiple = props.selectionMode === 'multiple';

    return (
        <Select
            fullWidth
            className={clsx(className, onCanvas && 'field-on-canvas')}
            aria-label={props['aria-label']}
            placeholder={placeholder}
            selectionMode={isMultiple ? 'multiple' : 'single'}
            value={props.value as SelectValue}
            onChange={(next) => {
                if (props.selectionMode === 'multiple') props.onChange(((next ?? []) as SelectKey[]).map(String));
                else if (next !== null && next !== undefined) props.onChange(String(next));
            }}
            onBlur={onBlur}
            isInvalid={isInvalid}
        >
            {label && <Label>{label}</Label>}
            <Select.Trigger>
                <Select.Value/>
                <Select.Indicator/>
            </Select.Trigger>
            {errorMessage && <FieldError>{errorMessage}</FieldError>}
            <Select.Popover>
                <ListBox selectionMode={isMultiple ? 'multiple' : 'single'}>
                    {options.map(o => (
                        <ListBox.Item key={o.id} id={o.id} textValue={o.label}>
                            {o.label}
                            <ListBox.ItemIndicator/>
                        </ListBox.Item>
                    ))}
                </ListBox>
            </Select.Popover>
        </Select>
    );
}
