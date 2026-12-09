'use client';

import type {ComponentProps, ReactNode} from 'react';
import {Button as HeroButton, Spinner, buttonVariants} from '@heroui/react';

/**
 * HeroUI v3 Button plus the conveniences v3 dropped: `isLoading` (shows a spinner and disables
 * the button via `isPending`) and `startContent` / `endContent`. Everything else is the plain v3
 * API (`variant`, `size`, `isIconOnly`, `onPress`, …).
 */
export type ButtonProps = Omit<ComponentProps<typeof HeroButton>, 'children'> & {
    isLoading?: boolean;
    startContent?: ReactNode;
    endContent?: ReactNode;
    children?: ReactNode;
};

export function Button({isLoading, startContent, endContent, children, isIconOnly, ...props}: ButtonProps) {
    return (
        <HeroButton isPending={isLoading} isIconOnly={isIconOnly} {...props}>
            {({isPending}) =>
                isIconOnly ? (
                    isPending ? <Spinner color="current" size="sm"/> : children
                ) : (
                    <>
                        {isPending ? <Spinner color="current" size="sm"/> : startContent}
                        {children}
                        {endContent}
                    </>
                )
            }
        </HeroButton>
    );
}

type LinkButtonProps = ComponentProps<'a'> & {
    variant?: ComponentProps<typeof HeroButton>['variant'];
    size?: ComponentProps<typeof HeroButton>['size'];
    startContent?: ReactNode;
    endContent?: ReactNode;
};

/** An `<a>` styled like a HeroUI v3 Button (v3 Buttons can't render as links). */
export function LinkButton({variant, size, startContent, endContent, className, children, ...props}: LinkButtonProps) {
    return (
        <a className={buttonVariants({variant, size, className})} {...props}>
            {startContent}
            {children}
            {endContent}
        </a>
    );
}
