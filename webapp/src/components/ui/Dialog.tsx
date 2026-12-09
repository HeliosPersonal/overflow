'use client';

import type {ReactNode} from 'react';
import {Modal} from '@heroui/react';

type Props = {
    isOpen: boolean;
    onClose: () => void;
    title: ReactNode;
    children: ReactNode;
    footer?: ReactNode;
    size?: 'xs' | 'sm' | 'md' | 'lg' | 'cover' | 'full';
    backdrop?: 'opaque' | 'blur' | 'transparent';
    /** Extra classes for the dialog panel (e.g. `sm:max-w-4xl`). */
    className?: string;
    bodyClassName?: string;
};

/** Controlled HeroUI v3 Modal (backdrop → container → dialog) with a heading, body and optional footer. */
export default function Dialog({
    isOpen, onClose, title, children, footer, size, backdrop, className, bodyClassName,
}: Props) {
    return (
        <Modal.Backdrop
            isOpen={isOpen}
            onOpenChange={(open) => { if (!open) onClose(); }}
            variant={backdrop}
        >
            <Modal.Container size={size} scroll="inside">
                <Modal.Dialog className={className}>
                    <Modal.CloseTrigger/>
                    <Modal.Header>
                        <Modal.Heading>{title}</Modal.Heading>
                    </Modal.Header>
                    <Modal.Body className={bodyClassName}>{children}</Modal.Body>
                    {footer && <Modal.Footer>{footer}</Modal.Footer>}
                </Modal.Dialog>
            </Modal.Container>
        </Modal.Backdrop>
    );
}
