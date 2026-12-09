'use client';

import type {ComponentProps, ReactNode} from 'react';
import {Checkbox as HeroCheckbox} from '@heroui/react';

export type CheckboxProps = Omit<ComponentProps<typeof HeroCheckbox>, 'children' | 'onChange'> & {
    /** Called with the new selected state. */
    onValueChange?: (isSelected: boolean) => void;
    /** Visible label; omit and pass `aria-label` for a bare checkbox. */
    children?: ReactNode;
};

/** HeroUI v3 Checkbox with the control + indicator (and optional label) composed for you. */
export function Checkbox({onValueChange, children, ...props}: CheckboxProps) {
    return (
        <HeroCheckbox onChange={onValueChange} {...props}>
            <HeroCheckbox.Content>
                <HeroCheckbox.Control>
                    <HeroCheckbox.Indicator/>
                </HeroCheckbox.Control>
                {children}
            </HeroCheckbox.Content>
        </HeroCheckbox>
    );
}
