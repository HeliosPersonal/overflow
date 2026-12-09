'use client';

import {PaginatedResult, Tag} from "@/lib/types";
import {useState, useTransition} from "react";
import {createTag, deleteTag, updateTag} from "@/lib/actions/tag-actions";
import {useForm} from "react-hook-form";
import {zodResolver} from "@hookform/resolvers/zod";
import {TagSchema, updateTagSchema, UpdateTagSchema} from "@/lib/schemas/tagSchema";
import {handleError, successToast} from "@/lib/util";
import {useRouter} from "next/navigation";
import AppPagination from "@/components/AppPagination";
import {useOverlayState} from '@heroui/react';
import AdminSearchForm from "../_components/AdminSearchForm";
import ConfirmDeleteDialog from "../_components/ConfirmDeleteDialog";
import AddTagForm from "./AddTagForm";
import TagRow from "./TagRow";

type Props = { data: PaginatedResult<Tag> }

export default function TagsTable({data}: Props) {
    const tags = data.items;
    const [editingId, setEditingId] = useState<string | null>(null);
    const [deletingTag, setDeletingTag] = useState<Tag | null>(null);
    const [isPending, startTransition] = useTransition();
    const {isOpen, open: onOpen, close: onClose} = useOverlayState();
    const router = useRouter();

    const editForm = useForm<UpdateTagSchema>({
        resolver: zodResolver(updateTagSchema),
        mode: 'onTouched',
    });

    const handleAdd = (formData: TagSchema, resetForm: () => void) => {
        startTransition(async () => {
            const {error} = await createTag(formData);
            if (error) { handleError(error); return; }
            successToast('Tag created');
            resetForm();
            router.refresh();
        });
    };

    const startEdit = (tag: Tag) => {
        setEditingId(tag.id);
        editForm.reset({name: tag.name, description: tag.description});
    };

    const handleUpdate = (formData: UpdateTagSchema, tag: Tag) => {
        startTransition(async () => {
            const {error} = await updateTag(tag.id, formData);
            if (error) { handleError(error); return; }
            successToast('Tag updated');
            setEditingId(null);
            router.refresh();
        });
    };

    const confirmDelete = (tag: Tag) => {
        setDeletingTag(tag);
        onOpen();
    };

    const handleDelete = () => {
        if (!deletingTag) return;
        startTransition(async () => {
            const {error} = await deleteTag(deletingTag.id);
            if (error) { handleError(error); return; }
            successToast('Tag deleted');
            onClose();
            setDeletingTag(null);
            router.refresh();
        });
    };

    return (
        <div className='flex flex-col gap-6'>
            <AddTagForm isPending={isPending} onAdd={handleAdd}/>

            <AdminSearchForm placeholder="Search by name or slug..." className="max-w-md"/>

            <p className="text-sm text-foreground-500">{data.totalCount} tag(s)</p>

            <div className='rounded-xl border border-default-200 overflow-hidden'>
                <table className='w-full text-sm'>
                    <thead className='bg-default-100 text-default-600'>
                        <tr>
                            <th className='text-left px-4 py-3 font-medium w-36'>Slug</th>
                            <th className='text-left px-4 py-3 font-medium w-40'>Name</th>
                            <th className='text-left px-4 py-3 font-medium'>Description</th>
                            <th className='text-right px-4 py-3 font-medium w-24'>Questions</th>
                            <th className='px-4 py-3 w-24'></th>
                        </tr>
                    </thead>
                    <tbody className='divide-y divide-default-100'>
                        {tags.map(tag => (
                            <TagRow
                                key={tag.id} tag={tag} isEditing={editingId === tag.id} isPending={isPending}
                                editForm={editForm} onSubmitEdit={handleUpdate} onStartEdit={startEdit}
                                onCancelEdit={() => setEditingId(null)} onDelete={confirmDelete}
                            />
                        ))}
                        {tags.length === 0 && (
                            <tr>
                                <td colSpan={5} className='px-4 py-8 text-center text-default-400'>
                                    No tags found.
                                </td>
                            </tr>
                        )}
                    </tbody>
                </table>
            </div>

            <AppPagination totalCount={data.totalCount}/>

            <ConfirmDeleteDialog
                isOpen={isOpen} onClose={onClose} title="Delete tag"
                isLoading={isPending} onConfirm={handleDelete}
            >
                Are you sure you want to delete the <strong>{deletingTag?.name}</strong> tag?
                This cannot be undone.
            </ConfirmDeleteDialog>
        </div>
    );
}
