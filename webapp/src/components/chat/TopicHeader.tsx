'use client';

import {useState} from "react";
import {Check, Pencil} from "lucide-react";
import {TextInput} from "@/components/ui/Field";
import ModelSelect from "@/components/chat/ModelSelect";
import {updateTopic} from "@/lib/actions/chat-actions";
import {errorToast} from "@/lib/toast";
import type {ChatModel} from "@/lib/types/chat";

export default function TopicHeader({topicId, title, models, modelId, onModelChange}: {
    topicId: string;
    title: string;
    models: ChatModel[];
    modelId: string;
    onModelChange: (id: string) => void;
}) {
    const [editing, setEditing] = useState(false);
    const [draft, setDraft] = useState(title);

    async function save() {
        const next = draft.trim();
        setEditing(false);
        if (!next || next === title) return;
        const {error} = await updateTopic(topicId, {title: next});
        if (error) errorToast(error);
    }

    return (
        <header className="flex items-center justify-between gap-3 px-4 py-2">
            {editing ? (
                <div className="flex min-w-0 flex-1 items-center gap-2">
                    <TextInput onCanvas aria-label="Topic title" value={draft} onValueChange={setDraft} autoFocus
                        onKeyDown={(e) => { if (e.key === "Enter") void save(); if (e.key === "Escape") setEditing(false); }}/>
                    <button type="button" aria-label="Save title" onClick={save} className="rounded-lg p-1.5 text-foreground-600 hover:bg-content3">
                        <Check className="h-4 w-4"/>
                    </button>
                </div>
            ) : (
                <h1 className="flex min-w-0 items-center gap-2 text-lg font-semibold text-foreground-800">
                    <span className="truncate">{title}</span>
                    <button type="button" aria-label="Rename chat" onClick={() => { setDraft(title); setEditing(true); }}
                        className="rounded-lg p-1.5 text-foreground-600 hover:bg-content3 hover:text-foreground-700">
                        <Pencil className="h-4 w-4"/>
                    </button>
                </h1>
            )}
            <ModelSelect models={models} value={modelId} onChange={onModelChange} className="w-36 shrink-0 sm:w-56" onCanvas/>
        </header>
    );
}
