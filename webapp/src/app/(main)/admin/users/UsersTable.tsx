'use client';

import {PaginatedResult, Profile} from "@/lib/types";
import {useState, useTransition} from "react";
import {adminDeleteUser, adminBulkDeleteUsers, adminUpdateUser} from "@/lib/actions/admin-actions";
import {useForm} from "react-hook-form";
import {zodResolver} from "@hookform/resolvers/zod";
import {Trash2} from "lucide-react";
import {handleError, successToast} from "@/lib/util";
import {useRouter} from "next/navigation";
import AppPagination from "@/components/AppPagination";
import {useOverlayState} from '@heroui/react';
import {Checkbox} from '@/components/ui/Checkbox';
import {Button} from '@/components/ui/Button';
import AdminSearchForm from "../_components/AdminSearchForm";
import ConfirmDeleteDialog from "../_components/ConfirmDeleteDialog";
import UserRow from "./UserRow";
import {updateSchema, type UpdateSchema} from "./user-schema";

type Props = { data: PaginatedResult<Profile> };

export default function UsersTable({data}: Props) {
    const profiles = data.items;
    const [selected, setSelected] = useState<Set<string>>(new Set());
    const [editingId, setEditingId] = useState<string | null>(null);
    const [editingAvatar, setEditingAvatar] = useState<string | null>(null);
    const [deletingUser, setDeletingUser] = useState<Profile | null>(null);
    const [bulkDeleting, setBulkDeleting] = useState(false);
    const [isPending, startTransition] = useTransition();
    const {isOpen, open: onOpen, close: onClose} = useOverlayState();
    const {isOpen: isBulkOpen, open: onBulkOpen, close: onBulkClose} = useOverlayState();
    const router = useRouter();

    const editForm = useForm<UpdateSchema>({
        resolver: zodResolver(updateSchema),
        mode: 'onTouched',
    });

    const toggleSelect = (userId: string) => {
        setSelected(prev => {
            const next = new Set(prev);
            if (next.has(userId)) next.delete(userId);
            else next.add(userId);
            return next;
        });
    };

    const toggleAll = () => {
        if (selected.size === profiles.length) {
            setSelected(new Set());
        } else {
            setSelected(new Set(profiles.map(p => p.userId)));
        }
    };

    // ── Edit ──
    const startEdit = (profile: Profile) => {
        setEditingId(profile.userId);
        setEditingAvatar(null);
        editForm.reset({displayName: profile.displayName, description: profile.description ?? ''});
    };

    const handleUpdate = (formData: UpdateSchema, userId: string) => {
        startTransition(async () => {
            const payload: { displayName?: string; description?: string; avatarUrl?: string } = {...formData};
            if (editingAvatar) payload.avatarUrl = editingAvatar;
            const {error} = await adminUpdateUser(userId, payload);
            if (error) {
                handleError(error);
                return;
            }
            successToast('User updated');
            setEditingId(null);
            setEditingAvatar(null);
            router.refresh();
        });
    };

    // ── Delete ──
    const confirmDelete = (profile: Profile) => {
        setDeletingUser(profile);
        onOpen();
    };

    const handleDelete = () => {
        if (!deletingUser) return;
        startTransition(async () => {
            const {error} = await adminDeleteUser(deletingUser.userId);
            if (error) {
                handleError(error);
                return;
            }
            successToast('User deletion queued');
            setSelected(prev => {
                const next = new Set(prev);
                next.delete(deletingUser.userId);
                return next;
            });
            onClose();
            setDeletingUser(null);
            router.refresh();
        });
    };

    // ── Bulk Delete ──
    const handleBulkDelete = () => {
        setBulkDeleting(true);
        startTransition(async () => {
            const {error} = await adminBulkDeleteUsers([...selected]);
            if (error) {
                handleError(error);
                setBulkDeleting(false);
                return;
            }
            successToast(`${selected.size} user deletion(s) queued`);
            setSelected(new Set());
            setBulkDeleting(false);
            onBulkClose();
            router.refresh();
        });
    };

    return (
        <div className="flex flex-col gap-4">
            {/* ── Toolbar ── */}
            <div className="flex items-center justify-between gap-3">
                <AdminSearchForm placeholder="Search by name or email..." className="flex-1 max-w-md"/>
                <div className="flex items-center gap-3">
                    <p className="text-sm text-foreground-500">{data.totalCount} user(s)</p>
                    {selected.size > 0 && (
                        <Button
                            variant="danger-soft"
                            size="sm"
                            startContent={<Trash2 className="h-4 w-4"/>}
                            onPress={onBulkOpen}
                        >
                            Delete {selected.size} selected
                        </Button>
                    )}
                </div>
            </div>

            {/* ── Table ── */}
            <div className="rounded-xl border border-default-200 overflow-hidden">
                <table className="w-full text-sm">
                    <thead className="bg-default-100 text-default-600">
                    <tr>
                        <th className="px-4 py-3 w-10">
                            <Checkbox
                                isSelected={profiles.length > 0 && selected.size === profiles.length}
                                isIndeterminate={selected.size > 0 && selected.size < profiles.length}
                                onValueChange={toggleAll}
                                aria-label="Select all users"
                            />
                        </th>
                        <th className="text-left px-4 py-3 font-medium w-14">Avatar</th>
                        <th className="text-left px-4 py-3 font-medium">Display Name</th>
                        <th className="text-left px-4 py-3 font-medium">Email</th>
                        <th className="text-left px-4 py-3 font-medium">Description</th>
                        <th className="text-right px-4 py-3 font-medium w-28">Reputation</th>
                        <th className="text-right px-4 py-3 font-medium w-32">Joined</th>
                        <th className="px-4 py-3 w-24"/>
                    </tr>
                    </thead>
                    <tbody className="divide-y divide-default-100">
                    {profiles.map(profile => (
                        <UserRow
                            key={profile.userId} profile={profile}
                            isSelected={selected.has(profile.userId)} isEditing={editingId === profile.userId}
                            isPending={isPending} editForm={editForm} editingAvatar={editingAvatar}
                            onAvatarChange={setEditingAvatar} onToggleSelect={toggleSelect}
                            onSubmitEdit={handleUpdate} onStartEdit={startEdit}
                            onCancelEdit={() => { setEditingId(null); setEditingAvatar(null); }}
                            onDelete={confirmDelete}
                        />
                    ))}
                    {profiles.length === 0 && (
                        <tr>
                            <td colSpan={8} className="px-4 py-8 text-center text-default-400">
                                No users found.
                            </td>
                        </tr>
                    )}
                    </tbody>
                </table>
            </div>

            {/* ── Pagination ── */}
            <AppPagination totalCount={data.totalCount}/>

            <ConfirmDeleteDialog
                isOpen={isOpen} onClose={onClose} title="Delete user"
                isLoading={isPending} onConfirm={handleDelete}
            >
                Are you sure you want to delete <strong>{deletingUser?.displayName}</strong>?
                This will remove the user from Keycloak, delete their profile, questions, answers, and votes.
                This cannot be undone.
            </ConfirmDeleteDialog>

            <ConfirmDeleteDialog
                isOpen={isBulkOpen} onClose={onBulkClose} title={`Delete ${selected.size} user(s)`}
                isLoading={bulkDeleting} onConfirm={handleBulkDelete} confirmLabel={`Delete ${selected.size} user(s)`}
            >
                Are you sure you want to delete <strong>{selected.size}</strong> user(s)?
                All their data (profiles, questions, answers, votes) will be permanently removed.
                This cannot be undone.
            </ConfirmDeleteDialog>
        </div>
    );
}
