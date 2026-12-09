'use client';

import {useState} from "react";
import {Chip, Spinner} from "@heroui/react";
import {Check, ChevronLeft, ChevronRight, Copy, RotateCw} from "lucide-react";
import MarkdownContent from "@/components/chat/MarkdownContent";
import {SearchProgress, SourcesList} from "@/components/chat/SearchSources";
import RatingButtons from "@/components/chat/RatingButtons";
import {Button} from "@/components/ui/Button";
import {Surface} from "@/components/ui/Surface";
import {useDelayedFlag} from "@/lib/hooks/useDelayedFlag";
import {addToast} from "@/lib/toast";
import {clampVariantIndex} from "@/lib/chat/turns";
import type {ChatErrorInfo} from "@/lib/chat/errors";
import type {SearchStep} from "@/lib/chat/streamReducer";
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

const iconBtn = "rounded-lg p-1.5 text-foreground-600 transition-colors motion-reduce:transition-none hover:bg-content3";

export function AssistantMessage({userMessageId, variants, modelNames, canRegenerate, onRegenerate}: {
    userMessageId: string;
    variants: ChatMessage[];
    modelNames: Record<string, string>;
    /** True only for the latest turn while no generation is running. */
    canRegenerate: boolean;
    onRegenerate: (userMessageId: string) => void;
}) {
    const [selected, setSelected] = useState<number | undefined>(undefined);
    const [copied, setCopied] = useState(false);
    const [seenCount, setSeenCount] = useState(variants.length);
    if (seenCount !== variants.length) { setSeenCount(variants.length); setSelected(undefined); } // jump to the newest variant

    const index = clampVariantIndex(selected, variants.length);
    const msg = variants[index];
    if (!msg) return null;
    const interrupted = msg.status !== "completed";

    async function copyAnswer() {
        try {
            await navigator.clipboard.writeText(msg.content);
            setCopied(true);
            setTimeout(() => setCopied(false), 1500);
        } catch {
            addToast({title: "Couldn't copy", description: "Clipboard access was blocked by the browser.", color: "danger"});
        }
    }

    return (
        <div className="flex max-w-3xl flex-col gap-1.5">
            <Surface level={2} className="px-4 py-3">
                {msg.content ? <MarkdownContent content={msg.content}/> : <p className="text-sm italic text-foreground-500">No content.</p>}
                <SourcesList sources={msg.sources} queries={msg.searchQueries}/>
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
                <button type="button" aria-label={copied ? "Copied" : "Copy answer"} className={iconBtn} onClick={() => void copyAnswer()}>
                    {copied ? <Check className="h-4 w-4"/> : <Copy className="h-4 w-4"/>}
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

export function AssistantDraft({text, searches, waitingFirstDelta, interrupted, error, canRetry, onRetry}: {
    text: string;
    searches: SearchStep[];
    waitingFirstDelta: boolean;
    interrupted: boolean;
    error: ChatErrorInfo | null;
    canRetry: boolean;
    onRetry: () => void;
}) {
    // Only explain the cold-start wait when it is actually long; fast replies never show the text.
    const slowStart = useDelayedFlag(waitingFirstDelta, 4000);
    // A running search already shows its own spinner in SearchProgress; avoid a second one.
    const searchRunning = searches.some(step => step.status === "running");
    return (
        <div className="flex max-w-3xl flex-col gap-1.5">
            <Surface level={2} className="px-4 py-3">
                <SearchProgress steps={searches}/>
                {text && <MarkdownContent content={text}/>}
                {waitingFirstDelta && !searchRunning && (
                    <p role="status" className="flex items-center gap-2 text-sm text-foreground-500">
                        <Spinner size="sm" className="motion-reduce:animate-none"/>
                        {slowStart && searches.length === 0 && " Model is loading — the first reply can take a minute…"}
                    </p>
                )}
                {interrupted && (
                    <div role="alert" className="mt-2 flex flex-wrap items-center gap-2">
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
