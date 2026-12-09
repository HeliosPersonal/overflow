'use client';

import type {ComponentProps, ReactNode} from 'react';
import {Switch as HeroSwitch} from '@heroui/react';

export type SwitchProps = Omit<ComponentProps<typeof HeroSwitch>, 'children' | 'onChange'> & {
    /** Called with the new selected state. */
    onValueChange?: (isSelected: boolean) => void;
    /** Visible label; omit and pass `aria-label` for a bare switch. */
    children?: ReactNode;
};

/** HeroUI v3 Switch with the control + thumb (and optional label) composed for you. */
export function Switch({onValueChange, children, ...props}: SwitchProps) {
    return (
        <HeroSwitch onChange={onValueChange} {...props}>
            <HeroSwitch.Content>
                <HeroSwitch.Control>
                    <HeroSwitch.Thumb/>
                </HeroSwitch.Control>
                {children}
            </HeroSwitch.Content>
        </HeroSwitch>
    );
}
