'use client';

import type {UseFormReturn} from "react-hook-form";
import type {Profile} from "@/lib/types";
import {Chip} from '@heroui/react';
import {useRouter} from "next/navigation";
import DiceBearAvatar from "@/components/DiceBearAvatar";
import AvatarPicker from "@/components/AvatarPicker";
import AvatarImage from "@/components/AvatarImage";
import {Checkbox} from '@/components/ui/Checkbox';
import {TextInput, TextAreaField} from '@/components/ui/Field';
import RowActions from "../_components/RowActions";
import type {UpdateSchema} from "./user-schema";

type Props = {
    profile: Profile;
    isSelected: boolean;
    isEditing: boolean;
    isPending: boolean;
    editForm: UseFormReturn<UpdateSchema>;
    editingAvatar: string | null;
    onAvatarChange: (json: string) => void;
    onToggleSelect: (userId: string) => void;
    onSubmitEdit: (data: UpdateSchema, userId: string) => void;
    onStartEdit: (profile: Profile) => void;
    onCancelEdit: () => void;
    onDelete: (profile: Profile) => void;
};

export default function UserRow({
    profile, isSelected, isEditing, isPending, editForm, editingAvatar, onAvatarChange,
    onToggleSelect, onSubmitEdit, onStartEdit, onCancelEdit, onDelete,
}: Props) {
    const router = useRouter();
    const {errors} = editForm.formState;
    const submit = editForm.handleSubmit(formData => onSubmitEdit(formData, profile.userId));

    return (
        <tr className="hover:bg-default-50 transition-colors">
            <td className="px-4 py-3">
                <Checkbox
                    isSelected={isSelected}
                    onValueChange={() => onToggleSelect(profile.userId)}
                    aria-label={`Select ${profile.displayName}`}
                />
            </td>
            <td className="px-4 py-3">
                {isEditing ? (
                    <AvatarPicker
                        seed={profile.userId}
                        value={editingAvatar ?? profile.avatarUrl}
                        onChange={onAvatarChange}
                    >
                        {({avatarSrc, onOpen}) => (
                            <button type="button" onClick={onOpen} className="group relative shrink-0">
                                <AvatarImage
                                    src={avatarSrc}
                                    alt="Avatar"
                                    className="h-8 w-8 rounded-full border-2 border-primary/40 group-hover:border-primary transition-all"
                                />
                                <span className="absolute inset-0 flex items-center justify-center rounded-full bg-black/40 opacity-0 group-hover:opacity-100 transition-opacity text-white text-[8px] font-medium">
                                    Edit
                                </span>
                            </button>
                        )}
                    </AvatarPicker>
                ) : (
                    <DiceBearAvatar
                        userId={profile.userId}
                        avatarJson={profile.avatarUrl}
                        size="sm"
                        name={profile.displayName.charAt(0)}
                    />
                )}
            </td>
            {isEditing ? (
                <td colSpan={4} className="px-4 py-3">
                    <form id={`edit-${profile.userId}`} onSubmit={submit} className="flex gap-3 items-start">
                        <TextInput
                            {...editForm.register('displayName')}
                            label="Name"
                            className="w-48"
                            isInvalid={!!errors.displayName}
                            errorMessage={errors.displayName?.message}
                        />
                        <TextAreaField
                            {...editForm.register('description')}
                            label="Description"
                            className="flex-1"
                            rows={1}
                            isInvalid={!!errors.description}
                            errorMessage={errors.description?.message}
                        />
                    </form>
                </td>
            ) : (
                <>
                    <td className="px-4 py-3">
                        <button
                            className="text-left hover:underline text-foreground-800 font-medium"
                            onClick={() => router.push(`/profiles/${profile.userId}`)}
                        >
                            {profile.displayName}
                        </button>
                    </td>
                    <td className="px-4 py-3 text-default-500 text-xs truncate max-w-45">
                        {profile.email || '—'}
                    </td>
                    <td className="px-4 py-3 text-default-500 line-clamp-1 max-w-xs">
                        {profile.description || '—'}
                    </td>
                    <td className="px-4 py-3 text-right">
                        <Chip size="sm" variant="soft">{profile.reputation}</Chip>
                    </td>
                </>
            )}
            <td className="px-4 py-3 text-right text-default-500 text-xs">
                {profile.joinedAt
                    ? new Date(profile.joinedAt).toLocaleDateString()
                    : '—'}
            </td>
            <td className="px-4 py-3">
                <RowActions
                    isEditing={isEditing} isSaving={isPending} entityLabel={`user ${profile.displayName}`}
                    onSave={() => void submit()} onCancel={onCancelEdit}
                    onEdit={() => onStartEdit(profile)} onDelete={() => onDelete(profile)}
                />
            </td>
        </tr>
    );
}
