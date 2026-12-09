'use client';

import type {ReactNode} from "react";
import {Button} from '@/components/ui/Button';
import Dialog from '@/components/ui/Dialog';

/** Cancel / destructive-confirm modal used by the admin tables. */
export default function ConfirmDeleteDialog({isOpen, onClose, title, isLoading, onConfirm, confirmLabel = 'Delete', children}: {
    isOpen: boolean;
    onClose: () => void;
    title: string;
    isLoading: boolean;
    onConfirm: () => void;
    confirmLabel?: string;
    children: ReactNode;
}) {
    return (
        <Dialog
            isOpen={isOpen}
            onClose={onClose}
            title={title}
            footer={<>
                <Button variant="secondary" onPress={onClose}>Cancel</Button>
                <Button variant="danger" isLoading={isLoading} onPress={onConfirm}>{confirmLabel}</Button>
            </>}
        >
            <p>{children}</p>
        </Dialog>
    );
}
