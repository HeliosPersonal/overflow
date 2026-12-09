'use client';

import {useEffect, useState} from "react";
import Composer from "@/components/chat/Composer";
import ChatGuestBanner from "@/components/chat/ChatGuestBanner";
import MessageList from "@/components/chat/MessageList";
import TopicHeader from "@/components/chat/TopicHeader";
import {updateTopic} from "@/lib/actions/chat-actions";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {useChatStream} from "@/lib/hooks/useChatStream";
import {readStoredModel, resolveModelId, writeStoredModel} from "@/lib/chat/model-select";
import type {ChatMessage, ChatModel, ChatTopic} from "@/lib/types/chat";

export default function ChatWindow({topic, models, messages, userId}: {topic: ChatTopic; models: ChatModel[]; messages: ChatMessage[]; userId?: string}) {
    const topicId = topic.id;
    const {send, regenerate, stop} = useChatStream(topicId);
    const status = useChatStore(s => s.status);
    const error = useChatStore(s => (s.topicId === topicId ? s.error : null));
    const draftAssistantId = useChatStore(s => (s.topicId === topicId && s.draftActive ? s.assistantMessageId : null));

    const [modelId, setModelId] = useState(() =>
        resolveModelId({models, topicDefaultId: topic.defaultModelId, stored: readStoredModel()}) ?? "");
    const supportsTools = models.find(m => m.id === modelId)?.supportsTools === true;
    const webSearchOn = useChatStore(s => s.webSearch);
    const webSearch = webSearchOn && supportsTools;
    const [seed, setSeed] = useState({text: "", nonce: 0});

    // Persisted copy arrived (after router.refresh): drop the optimistic draft.
    useEffect(() => {
        if (draftAssistantId && status !== "streaming" && messages.some(m => m.id === draftAssistantId)) {
            useChatStore.getState().dispatch({type: "reset"});
        }
    }, [draftAssistantId, status, messages]);

    // First message of a freshly created topic is handed over by /chat. The timeout keeps React
    // StrictMode's mount → unmount → mount from starting (and then aborting) the stream twice.
    useEffect(() => {
        const timer = setTimeout(() => {
            const pending = useChatStore.getState().takePendingStart(topicId);
            if (!pending) return;
            void send(pending.content, pending.modelId, {isFirstExchange: true, webSearch: pending.webSearch}).then(({started}) => {
                if (!started) setSeed(s => ({text: pending.content, nonce: s.nonce + 1})); // spec §5.4: keep the text
            });
        }, 0);
        return () => clearTimeout(timer);
    }, [topicId, send]);

    function onModelChange(id: string) {
        setModelId(id);
        writeStoredModel(id);
        void updateTopic(topicId, {defaultModelId: id}); // persisted per topic (DefaultModelId)
    }

    return (
        <div className="flex h-full min-h-0 flex-col">
            <TopicHeader topicId={topicId} title={topic.title} models={models} modelId={modelId} onModelChange={onModelChange}/>
            <MessageList
                topicId={topicId}
                messages={messages}
                models={models}
                onRegenerate={(userMessageId) => void regenerate(userMessageId, modelId, webSearch)}
            />
            <div className="mx-auto w-full max-w-3xl space-y-3 px-4 pb-4">
                {error?.kind === "guest" && <ChatGuestBanner userId={userId}/>}
                <Composer
                    key={seed.nonce}
                    initialText={seed.text}
                    models={models}
                    modelId={modelId}
                    onModelChange={onModelChange}
                    supportsTools={supportsTools}
                    isStreaming={status === "streaming"}
                    onStop={stop}
                    onSend={(text, clear) => void send(text, modelId, {onAccepted: clear, isFirstExchange: messages.length === 0, webSearch})}
                />
            </div>
        </div>
    );
}
