'use client';

import {Check, Pencil, Trash2, X} from "lucide-react";
import {Button} from '@/components/ui/Button';

/** Edit/delete (or save/cancel while editing) icon buttons at the end of an admin table row. */
export default function RowActions({isEditing, isSaving, entityLabel, onSave, onCancel, onEdit, onDelete}: {
    isEditing: boolean;
    isSaving: boolean;
    entityLabel: string;
    onSave: () => void;
    onCancel: () => void;
    onEdit: () => void;
    onDelete: () => void;
}) {
    return (
        <div className="flex items-center justify-end gap-1">
            {isEditing ? (
                <>
                    <Button variant="secondary" className="bg-success-soft text-success-soft-foreground"
                        isIconOnly size="sm" isLoading={isSaving} aria-label={`Save ${entityLabel}`} onPress={onSave}>
                        <Check className="h-4 w-4"/>
                    </Button>
                    <Button variant="secondary" isIconOnly size="sm" aria-label="Cancel editing" onPress={onCancel}>
                        <X className="h-4 w-4"/>
                    </Button>
                </>
            ) : (
                <>
                    <Button variant="secondary" isIconOnly size="sm" aria-label={`Edit ${entityLabel}`} onPress={onEdit}>
                        <Pencil className="h-4 w-4"/>
                    </Button>
                    <Button variant="danger-soft" isIconOnly size="sm" aria-label={`Delete ${entityLabel}`} onPress={onDelete}>
                        <Trash2 className="h-4 w-4"/>
                    </Button>
                </>
            )}
        </div>
    );
}
