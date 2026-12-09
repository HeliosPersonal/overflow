'use client';

import {useRef, useState} from "react";
import Link from "next/link";
import {useRouter} from "next/navigation";
import {Dropdown, Label} from "@heroui/react";
import {MoreHorizontal, Pin} from "lucide-react";
import clsx from "clsx";
import {TextInput} from "@/components/ui/Field";
import ConfirmDeleteDialog from "@/app/(main)/admin/_components/ConfirmDeleteDialog";
import {normalizeRename} from "@/lib/chat/topic-list";
import {deleteTopic, updateTopic} from "@/lib/actions/chat-actions";
import {errorToast} from "@/lib/toast";
import type {ChatTopic} from "@/lib/types/chat";

export type TopicChange =
    | {kind: "rename"; id: string; title: string}
    | {kind: "pin"; id: string; isPinned: boolean}
    | {kind: "delete"; id: string};

export default function TopicItem({topic, active, onNavigate, onChanged}: {
    topic: ChatTopic;
    active: boolean;
    onNavigate?: () => void;
    onChanged: (change: TopicChange) => void;
}) {
    const router = useRouter();
    const [renaming, setRenaming] = useState(false);
    const [title, setTitle] = useState(topic.title);
    const [confirmOpen, setConfirmOpen] = useState(false);
    const [busy, setBusy] = useState(false);

    // Enter/Escape unmount the input, which fires blur: without this guard a rename would commit twice
    // (Enter + blur) or Escape would commit via blur.
    const renameDone = useRef(false);

    function startRename() {
        renameDone.current = false;
        setTitle(topic.title);
        setRenaming(true);
    }

    function cancelRename() {
        if (renameDone.current) return;
        renameDone.current = true;
        setTitle(topic.title);
        setRenaming(false);
    }

    async function commitRename() {
        if (renameDone.current) return;
        renameDone.current = true;
        const next = normalizeRename(title, topic.title);
        setRenaming(false);
        if (!next) { setTitle(topic.title); return; }
        const {error} = await updateTopic(topic.id, {title: next});
        if (error) { errorToast(error); setTitle(topic.title); return; }
        onChanged({kind: "rename", id: topic.id, title: next});
    }

    async function togglePin() {
        const isPinned = !topic.isPinned;
        const {error} = await updateTopic(topic.id, {isPinned});
        if (error) { errorToast(error); return; }
        onChanged({kind: "pin", id: topic.id, isPinned});
    }

    async function confirmDelete() {
        setBusy(true);
        const {error} = await deleteTopic(topic.id);
        setBusy(false);
        if (error && error.status !== 404) { errorToast(error); return; }
        setConfirmOpen(false);
        onChanged({kind: "delete", id: topic.id});
        if (active) router.replace("/chat");
    }

    return (
        <li className="group relative">
            {renaming ? (
                <TextInput
                    aria-label="Topic title"
                    value={title}
                    onValueChange={setTitle}
                    autoFocus
                    onBlur={commitRename}
                    onKeyDown={(e) => {
                        if (e.key === "Enter") void commitRename();
                        if (e.key === "Escape") cancelRename();
                    }}
                />
            ) : (
                <Link
                    href={`/chat/${topic.id}`}
                    onClick={onNavigate}
                    className={clsx(
                        "flex items-center gap-2 rounded-xl py-2 pl-3 pr-9 text-sm transition-colors motion-reduce:transition-none",
                        active ? "bg-content3 text-foreground-800 shadow-raise-sm" : "text-foreground-600 hover:bg-content2",
                    )}
                >
                    {topic.isPinned && <Pin className="h-3.5 w-3.5 shrink-0 text-foreground-500"/>}
                    <span className="truncate">{topic.title}</span>
                </Link>
            )}

            {!renaming && (
                <div className="absolute right-1 top-1/2 -translate-y-1/2 transition-opacity motion-reduce:transition-none focus-within:opacity-100 [@media(hover:hover)]:opacity-0 [@media(hover:hover)]:focus-within:opacity-100 [@media(hover:hover)]:group-hover:opacity-100">
                    <Dropdown>
                        <Dropdown.Trigger aria-label="Topic actions" className="rounded-lg p-1.5 text-foreground-500 hover:bg-content3">
                            <MoreHorizontal className="h-4 w-4"/>
                        </Dropdown.Trigger>
                        <Dropdown.Popover>
                            <Dropdown.Menu>
                                <Dropdown.Item id="pin" textValue="Pin" onPress={togglePin}>
                                    <Label>{topic.isPinned ? "Unpin" : "Pin"}</Label>
                                </Dropdown.Item>
                                <Dropdown.Item id="rename" textValue="Rename" onPress={startRename}>
                                    <Label>Rename</Label>
                                </Dropdown.Item>
                                <Dropdown.Item id="delete" textValue="Delete" variant="danger" onPress={() => setConfirmOpen(true)}>
                                    <Label>Delete</Label>
                                </Dropdown.Item>
                            </Dropdown.Menu>
                        </Dropdown.Popover>
                    </Dropdown>
                </div>
            )}

            <ConfirmDeleteDialog
                isOpen={confirmOpen}
                onClose={() => setConfirmOpen(false)}
                title="Delete chat"
                isLoading={busy}
                onConfirm={confirmDelete}
            >
                Delete &quot;{topic.title}&quot; and all its messages? This cannot be undone.
            </ConfirmDeleteDialog>
        </li>
    );
}
