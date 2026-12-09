'use client';

import type {UseFormReturn} from "react-hook-form";
import type {Tag} from "@/lib/types";
import type {UpdateTagSchema} from "@/lib/schemas/tagSchema";
import {Chip} from '@heroui/react';
import {TextInput, TextAreaField} from '@/components/ui/Field';
import RowActions from "../_components/RowActions";

type Props = {
    tag: Tag;
    isEditing: boolean;
    isPending: boolean;
    editForm: UseFormReturn<UpdateTagSchema>;
    onSubmitEdit: (data: UpdateTagSchema, tag: Tag) => void;
    onStartEdit: (tag: Tag) => void;
    onCancelEdit: () => void;
    onDelete: (tag: Tag) => void;
};

export default function TagRow({tag, isEditing, isPending, editForm, onSubmitEdit, onStartEdit, onCancelEdit, onDelete}: Props) {
    const {errors} = editForm.formState;
    const submit = editForm.handleSubmit(formData => onSubmitEdit(formData, tag));

    return (
        <tr className='hover:bg-default-50 transition-colors'>
            {isEditing ? (
                <td colSpan={4} className='px-4 py-3'>
                    <form id={`edit-${tag.id}`} onSubmit={submit} className='flex gap-3 items-start'>
                        <TextInput
                            {...editForm.register('name')}
                            label='Name'
                            className='w-40'
                            isInvalid={!!errors.name}
                            errorMessage={errors.name?.message}
                        />
                        <TextAreaField
                            {...editForm.register('description')}
                            label='Description'
                            className='flex-1'
                            rows={1}
                            isInvalid={!!errors.description}
                            errorMessage={errors.description?.message}
                        />
                    </form>
                </td>
            ) : (
                <>
                    <td className='px-4 py-3'>
                        <Chip variant="tertiary" size='sm'>{tag.slug}</Chip>
                    </td>
                    <td className='px-4 py-3 font-medium'>{tag.name}</td>
                    <td className='px-4 py-3 text-default-600 line-clamp-2'>{tag.description}</td>
                    <td className='px-4 py-3 text-right text-default-500'>{tag.usageCount}</td>
                </>
            )}
            <td className='px-4 py-3'>
                <RowActions
                    isEditing={isEditing} isSaving={isPending} entityLabel={`tag ${tag.name}`}
                    onSave={() => void submit()} onCancel={onCancelEdit}
                    onEdit={() => onStartEdit(tag)} onDelete={() => onDelete(tag)}
                />
            </td>
        </tr>
    );
}
