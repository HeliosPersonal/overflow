'use client';

import {useRef, useState} from "react";
import {useRouter} from "next/navigation";
import {MessageSquare} from "lucide-react";
import Composer from "@/components/chat/Composer";
import ChatGuestBanner from "@/components/chat/ChatGuestBanner";
import {createTopic} from "@/lib/actions/chat-actions";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {mapChatError, type ChatErrorInfo} from "@/lib/chat/errors";
import {readStoredModel, resolveModelId, writeStoredModel} from "@/lib/chat/model-select";
import {addToast} from "@/lib/toast";
import type {ChatModel} from "@/lib/types/chat";

export default function NewChat({models, userId}: {models: ChatModel[]; userId?: string}) {
    const router = useRouter();
    const queueStart = useChatStore(s => s.queueStart);
    const [modelId, setModelId] = useState(() => resolveModelId({models, stored: readStoredModel()}) ?? "");
    const supportsTools = models.find(m => m.id === modelId)?.supportsTools === true;
    const webSearchOn = useChatStore(s => s.webSearch);
    const [guestError, setGuestError] = useState<ChatErrorInfo | null>(null);

    // Guards against double-submit (Enter twice / click during the round trip) creating duplicate topics.
    const sendingRef = useRef(false);
    const [sending, setSending] = useState(false);

    async function onSend(text: string, clear: () => void) {
        if (sendingRef.current) return;
        sendingRef.current = true;
        setSending(true);
        let created: Awaited<ReturnType<typeof createTopic>>;
        try {
            created = await createTopic(modelId);
        } catch {
            sendingRef.current = false;
            setSending(false);
            addToast({title: "Couldn't start the chat", description: "Please try again.", color: "danger"});
            return;
        }
        const {data, error} = created;
        if (error || !data) {
            sendingRef.current = false;
            setSending(false);
            const info = mapChatError({status: error?.status});
            if (info.kind === "guest") setGuestError(info);
            else addToast({title: info.title, description: error?.message ?? info.description, color: "danger"});
            return; // composer text is preserved
        }
        clear();
        queueStart({topicId: data.id, content: text, modelId, webSearch: webSearchOn && supportsTools});
        router.replace(`/chat/${data.id}`); // stays "sending" until the route swaps this component out
    }

    return (
        <div className="mx-auto flex h-full w-full max-w-3xl flex-col justify-center gap-6 px-4 py-8">
            <div className="text-center">
                <MessageSquare className="mx-auto mb-3 h-10 w-10 text-primary"/>
                <h1 className="text-3xl font-semibold text-foreground-800">What can I help with?</h1>
                <p className="mt-1 text-foreground-600">Pick a model and start a new chat.</p>
            </div>
            {guestError && <ChatGuestBanner userId={userId}/>}
            {models.length === 0 && (
                <p className="text-center text-sm text-danger">No models are available right now.</p>
            )}
            <Composer
                models={models}
                modelId={modelId}
                onModelChange={(id) => { setModelId(id); writeStoredModel(id); }}
                onSend={onSend}
                supportsTools={supportsTools}
                busy={sending}
                autoFocus
            />
        </div>
    );
}
