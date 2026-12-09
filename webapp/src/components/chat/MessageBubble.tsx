'use client';

import {useState} from "react";
import {Chip, Spinner} from "@heroui/react";
import {ChevronLeft, ChevronRight, Copy, RotateCw} from "lucide-react";
import MarkdownContent from "@/components/chat/MarkdownContent";
import RatingButtons from "@/components/chat/RatingButtons";
import {Button} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";
import {clampVariantIndex} from "@/lib/chat/turns";
import type {ChatErrorInfo} from "@/lib/chat/errors";
import type {ChatMessage} from "@/lib/types/chat";

export function UserBubble({text}: {text: string}) {
    return (
        <div className="flex justify-end">
            <Surface level={3} className="max-w-[85%] whitespace-pre-wrap break-words px-4 py-2.5 text-foreground-800">
                {text}
            </Surface>
        </div>
    );
}

const iconBtn = "rounded-lg p-1.5 text-foreground-600 transition-colors hover:bg-content3";

export function AssistantMessage({userMessageId, variants, modelNames, canRegenerate, onRegenerate}: {
    userMessageId: string;
    variants: ChatMessage[];
    modelNames: Record<string, string>;
    /** True only for the latest turn while no generation is running. */
    canRegenerate: boolean;
    onRegenerate: (userMessageId: string) => void;
}) {
    const [selected, setSelected] = useState<number | undefined>(undefined);
    const [seenCount, setSeenCount] = useState(variants.length);
    if (seenCount !== variants.length) { setSeenCount(variants.length); setSelected(undefined); } // jump to the newest variant

    const index = clampVariantIndex(selected, variants.length);
    const msg = variants[index];
    if (!msg) return null;
    const interrupted = msg.status !== "completed";

    return (
        <div className="flex max-w-3xl flex-col gap-1.5">
            <Surface level={2} className="px-4 py-3">
                {msg.content ? <MarkdownContent content={msg.content}/> : <p className="text-sm italic text-foreground-500">No content.</p>}
                {interrupted && (
                    <Chip size="sm" variant="soft" color="warning" className="mt-2">
                        {msg.status === "stopped" ? "Stopped" : "Interrupted"}
                    </Chip>
                )}
            </Surface>
            <div className="flex flex-wrap items-center gap-0.5 px-1 text-xs text-foreground-600">
                {msg.modelId && <span className="mr-2">{modelNames[msg.modelId] ?? msg.modelId}</span>}
                {variants.length > 1 && (
                    <span className="mr-2 inline-flex items-center">
                        <button type="button" aria-label="Previous answer" className={iconBtn} disabled={index === 0} onClick={() => setSelected(index - 1)}>
                            <ChevronLeft className="h-4 w-4"/>
                        </button>
                        <span className="tabular-nums">{index + 1}/{variants.length}</span>
                        <button type="button" aria-label="Next answer" className={iconBtn} disabled={index === variants.length - 1} onClick={() => setSelected(index + 1)}>
                            <ChevronRight className="h-4 w-4"/>
                        </button>
                    </span>
                )}
                <button type="button" aria-label="Copy answer" className={iconBtn} onClick={() => navigator.clipboard.writeText(msg.content).catch(() => undefined)}>
                    <Copy className="h-4 w-4"/>
                </button>
                <RatingButtons messageId={msg.id} rating={msg.rating}/>
                {canRegenerate && (
                    <Button size="sm" variant="ghost" startContent={<RotateCw className="h-3.5 w-3.5"/>} onPress={() => onRegenerate(userMessageId)}>
                        {interrupted ? "Retry" : "Regenerate"}
                    </Button>
                )}
            </div>
        </div>
    );
}

export function AssistantDraft({text, waitingFirstDelta, interrupted, error, canRetry, onRetry}: {
    text: string;
    waitingFirstDelta: boolean;
    interrupted: boolean;
    error: ChatErrorInfo | null;
    canRetry: boolean;
    onRetry: () => void;
}) {
    return (
        <div className="flex max-w-3xl flex-col gap-1.5">
            <Surface level={2} className="px-4 py-3">
                {text && <MarkdownContent content={text}/>}
                {waitingFirstDelta && (
                    <p className="flex items-center gap-2 text-sm text-foreground-500">
                        <Spinner size="sm"/> Model is loading — the first reply can take a minute…
                    </p>
                )}
                {interrupted && (
                    <div className="mt-2 flex flex-wrap items-center gap-2">
                        <Chip size="sm" variant="soft" color="warning">Interrupted</Chip>
                        {error && <span className="text-sm text-foreground-500">{error.description}</span>}
                        {canRetry && (
                            <Button size="sm" variant="secondary" startContent={<RotateCw className="h-3.5 w-3.5"/>} onPress={onRetry}>
                                Retry
                            </Button>
                        )}
                    </div>
                )}
            </Surface>
        </div>
    );
}
