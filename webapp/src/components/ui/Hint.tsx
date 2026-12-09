'use client';

import {Children, type ComponentProps, isValidElement, type ReactNode} from 'react';
import {Focusable, Tooltip} from '@heroui/react';
import {Button} from './Button';

type Placement = 'top' | 'bottom' | 'left' | 'right';

type Props = {
    content: ReactNode;
    placement?: Placement;
    /** Hover delay in ms (HeroUI v3 default is 1500ms; the app uses 0). */
    delay?: number;
    isDisabled?: boolean;
    /** A single focusable element (HeroUI Button, <button>, <a>, or a span/div that should show the hint). */
    children: ComponentProps<typeof Focusable>['children'];
};

/**
 * Tooltip with the v2-style `content` / `placement` API on top of HeroUI v3's compound Tooltip.
 * The app's Button (HeroUI RAC button) is a valid trigger as-is; any other element is wrapped in React Aria's
 * `Focusable` so hover/focus are wired without adding an extra tab stop.
 */
export default function Hint({content, placement = 'top', delay = 0, isDisabled, children}: Props) {
    const child = Children.only(children);
    const isHeroButton = isValidElement(child) && (child.type as unknown) === Button;
    return (
        <Tooltip delay={delay} isDisabled={isDisabled}>
            {isHeroButton ? child : <Focusable>{child}</Focusable>}
            <Tooltip.Content placement={placement}>{content}</Tooltip.Content>
        </Tooltip>
    );
}
