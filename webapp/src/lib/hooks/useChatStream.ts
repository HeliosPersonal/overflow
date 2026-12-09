'use client';

import {useCallback, useEffect, useRef} from "react";
import {useRouter} from "next/navigation";
import {useChatStore} from "@/lib/hooks/useChatStore";
import {ChatRequestError, isAbortError, streamChat} from "@/lib/chat/stream-client";
import {mapChatError, mapStreamError} from "@/lib/chat/errors";
import {addToast} from "@/lib/toast";

export type SendOptions = {
    /** Called once when the server accepted the message (`start` event). Used to clear the composer. */
    onAccepted?: () => void;
    /** First exchange of a topic: schedule extra refreshes so the async auto-title shows up. */
    isFirstExchange?: boolean;
    /** Let the model search the web for this message (model must support tools). */
    webSearch?: boolean;
};

const REFRESH_DELAYS_MS = [1500];
const FIRST_EXCHANGE_REFRESH_DELAYS_MS = [5000, 12000];

export function useChatStream(topicId: string) {
    const router = useRouter();
    const abortRef = useRef<AbortController | null>(null);

    // Leaving the topic aborts the request; ChatService records the reply as `stopped`.
    useEffect(() => () => abortRef.current?.abort(), []);

    const run = useCallback(async (
        url: string,
        body: unknown,
        begin: {userText: string; modelId: string; regenerateOf: string | null},
        options: SendOptions = {},
    ): Promise<{started: boolean}> => {
        const store = useChatStore.getState();
        if (store.status === "streaming") {
            const e = mapChatError({status: 409});
            addToast({title: e.title, description: e.description, color: "warning"});
            return {started: false};
        }

        const streamId = crypto.randomUUID();
        const controller = new AbortController();
        abortRef.current = controller;
        const {dispatch} = store;
        dispatch({type: "begin", streamId, topicId, ...begin});

        let started = false;
        let terminal = false;
        try {
            for await (const ev of streamChat({url, body, signal: controller.signal})) {
                switch (ev.type) {
                    case "start":
                        started = true;
                        dispatch({type: "start", streamId, userMessageId: ev.userMessageId,
                            assistantMessageId: ev.assistantMessageId, modelId: ev.modelId});
                        options.onAccepted?.();
                        break;
                    case "delta":
                        dispatch({type: "delta", streamId, text: ev.text});
                        break;
                    case "toolStart":
                        dispatch({type: "toolStart", streamId, id: ev.id, query: ev.query});
                        break;
                    case "toolEnd":
                        dispatch({type: "toolEnd", streamId, id: ev.id, sources: ev.sources, failed: ev.failed});
                        break;
                    case "done":
                        terminal = true;
                        dispatch({type: "done", streamId});
                        break;
                    case "error":
                        terminal = true;
                        dispatch({type: "interrupted", streamId, error: mapStreamError(ev.code, ev.message)});
                        break;
                }
            }
            if (!terminal) {
                dispatch({type: "interrupted", streamId, error: mapStreamError("stream_closed", "")});
            }
        } catch (e) {
            if (isAbortError(e)) {
                // Aborted before `start`: no reply exists, so don't leave an empty draft bubble behind.
                dispatch({type: started ? "stopped" : "discard", streamId});
            } else if (e instanceof ChatRequestError) {
                dispatch({type: "startFailed", streamId, error: e.info});
                if (e.info.kind !== "guest") {
                    addToast({title: e.info.title, description: e.info.description,
                        color: e.info.kind === "busy" || e.info.kind === "rateLimited" ? "warning" : "danger"});
                }
            } else {
                dispatch({type: "interrupted", streamId, error: mapStreamError("network", "The connection was lost.")});
            }
        } finally {
            if (abortRef.current === controller) abortRef.current = null;
            if (started) {
                router.refresh();
                const delays = options.isFirstExchange
                    ? [...REFRESH_DELAYS_MS, ...FIRST_EXCHANGE_REFRESH_DELAYS_MS]
                    : REFRESH_DELAYS_MS;
                for (const delay of delays) setTimeout(() => router.refresh(), delay);
            }
        }
        return {started};
    }, [router, topicId]);

    const send = useCallback((content: string, modelId: string, options?: SendOptions) =>
        run(`/api/chat/${topicId}/stream`, {content, modelId, webSearch: options?.webSearch === true},
            {userText: content, modelId, regenerateOf: null}, options),
    [run, topicId]);

    /** `userMessageId` is the user message whose answer is regenerated (must be the latest turn). */
    const regenerate = useCallback((userMessageId: string, modelId: string, webSearch = false) =>
        run(`/api/chat/${topicId}/regenerate/${userMessageId}`, {modelId, webSearch},
            {userText: "", modelId, regenerateOf: userMessageId}),
    [run, topicId]);

    const stop = useCallback(() => abortRef.current?.abort(), []);

    return {send, regenerate, stop};
}
