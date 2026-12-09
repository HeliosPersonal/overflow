import {parseChatStreamEvent, type ChatStreamEvent} from "@/lib/schemas/chat";
import {mapChatError, type ChatErrorInfo} from "@/lib/chat/errors";
import {readSseFrames} from "@/lib/chat/sse";

/** Thrown only for failures *before* the stream starts (HTTP error or network failure). */
export class ChatRequestError extends Error {
    constructor(readonly info: ChatErrorInfo) {
        super(info.description);
        this.name = "ChatRequestError";
    }
}

export function isAbortError(e: unknown): boolean {
    return typeof e === "object" && e !== null && (e as {name?: string}).name === "AbortError";
}

export type StreamChatOptions = {
    url: string;
    body: unknown;
    signal?: AbortSignal;
    fetchFn?: typeof fetch;
};

/**
 * POSTs to a chat SSE endpoint and yields validated events.
 * - Pre-stream failures throw `ChatRequestError`.
 * - Aborts rethrow the original `AbortError`.
 * - Mid-stream network drops propagate the underlying error (the caller treats a non-abort,
 *   non-ChatRequestError throw — or a stream ending without `done`/`error` — as "interrupted").
 */
export async function* streamChat({url, body, signal, fetchFn = fetch}: StreamChatOptions): AsyncGenerator<ChatStreamEvent> {
    let response: Response;
    try {
        response = await fetchFn(url, {
            method: "POST",
            headers: {"Content-Type": "application/json", Accept: "text/event-stream"},
            body: JSON.stringify(body),
            signal,
            cache: "no-store",
        });
    } catch (e) {
        if (isAbortError(e)) throw e;
        throw new ChatRequestError(mapChatError({}));
    }

    if (!response.ok) {
        const parsed: unknown = await response.json().catch(() => undefined);
        throw new ChatRequestError(mapChatError({
            status: response.status,
            body: parsed,
            retryAfter: response.headers.get("Retry-After"),
        }));
    }
    if (!response.body) throw new ChatRequestError(mapChatError({}));

    for await (const frame of readSseFrames(response.body)) {
        const event = parseChatStreamEvent(frame.event, frame.data);
        if (event) yield event;
    }
}
