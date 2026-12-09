'use client';

import {useEffect} from "react";
import {AssistantDraft, AssistantMessage, UserBubble} from "@/components/chat/MessageBubble";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {useStickToBottom} from "@/lib/hooks/useStickToBottom";
import {buildTurns} from "@/lib/chat/turns";
import type {ChatMessage, ChatModel} from "@/lib/types/chat";

export default function MessageList({topicId, messages, models, onRegenerate}: {
    topicId: string;
    messages: ChatMessage[];
    models: ChatModel[];
    onRegenerate: (userMessageId: string) => void;
}) {
    const draft = useChatStore();
    const turns = buildTurns(messages);
    const modelNames = Object.fromEntries(models.map(m => [m.id, m.displayName]));

    const persisted = (id: string | null) => !!id && messages.some(m => m.id === id);
    const draftVisible = draft.draftActive && draft.topicId === topicId && !persisted(draft.assistantMessageId);
    const streaming = draft.status === "streaming";

    const {ref, onScroll, forceStick} = useStickToBottom(`${messages.length}:${draftVisible}:${draft.text.length}`);
    useEffect(() => { if (draft.streamId) forceStick(); }, [draft.streamId, forceStick]);

    const showsDraftFor = (userId: string) =>
        draftVisible && (draft.regenerateOf ? draft.regenerateOf === userId : draft.userMessageId === userId);

    const draftNode = (
        <AssistantDraft
            text={draft.text}
            searches={draft.searches}
            waitingFirstDelta={draft.waitingFirstDelta}
            interrupted={draft.outcome === "interrupted"}
            error={draft.error}
            canRetry={!!draft.userMessageId && !streaming}
            onRetry={() => draft.userMessageId && onRegenerate(draft.userMessageId)}
        />
    );

    // Optimistic turn: the user message has not been persisted/echoed back by the server yet.
    const optimisticUser = draftVisible && !draft.regenerateOf && draft.userText !== "" &&
        !turns.some(t => t.user.id === draft.userMessageId);

    // Streaming deltas are not announced one by one (too noisy): a hidden live region announces start and completion only.
    const forThisTopic = draft.topicId === topicId;
    const announcement = forThisTopic && streaming ? "Assistant is replying."
        : forThisTopic && draft.outcome === "done" ? "Reply complete." : "";

    return (
        <div ref={ref} onScroll={onScroll} className="min-h-0 flex-1 overflow-y-auto">
            <div role="status" aria-live="polite" className="sr-only">{announcement}</div>
            <div className="mx-auto flex w-full max-w-3xl flex-col gap-5 px-4 py-6">
                {turns.length === 0 && !optimisticUser && (
                    <p className="py-16 text-center text-foreground-600">Send a message to start the conversation.</p>
                )}
                {turns.map((turn, i) => (
                    <div key={turn.user.id} className="flex flex-col gap-3">
                        <UserBubble text={turn.user.content}/>
                        {showsDraftFor(turn.user.id) ? draftNode : turn.variants.length > 0 && (
                            <AssistantMessage
                                userMessageId={turn.user.id}
                                variants={turn.variants}
                                modelNames={modelNames}
                                canRegenerate={i === turns.length - 1 && !streaming}
                                onRegenerate={onRegenerate}
                            />
                        )}
                    </div>
                ))}
                {optimisticUser && (
                    <div className="flex flex-col gap-3">
                        <UserBubble text={draft.userText}/>
                        {draftNode}
                    </div>
                )}
            </div>
        </div>
    );
}
