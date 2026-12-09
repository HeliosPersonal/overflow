import {describe, expect, it} from "vitest";
import {ChatRequestError, isAbortError, streamChat} from "./stream-client";

const ID = "0199aaaa-bbbb-7ccc-8ddd-eeeeffff0001";

function sseResponse(chunks: string[], init: ResponseInit = {status: 200}): Response {
    const enc = new TextEncoder();
    const body = new ReadableStream<Uint8Array>({
        start(c) {
            for (const chunk of chunks) c.enqueue(enc.encode(chunk));
            c.close();
        },
    });
    return new Response(body, {...init, headers: {"Content-Type": "text/event-stream", ...(init.headers ?? {})}});
}

async function collect(gen: AsyncGenerator<unknown>) {
    const out: unknown[] = [];
    for await (const e of gen) out.push(e);
    return out;
}

describe("streamChat", () => {
    it("yields validated events, tolerating split chunks and unknown events", async () => {
        const fetchFn = async () => sseResponse([
            `event: start\ndata: {"userMessageId":"${ID}","assistantMessageId":"${ID}","modelId":"m"}\n\nevent: del`,
            'ta\ndata: {"text":"Hi"}\n\nevent: ping\ndata: {}\n\n',
            'event: done\ndata: {"usage":{"promptTokens":1,"completionTokens":2,"estimated":true},"latencyMs":5,"ttftMs":2}\n\n',
        ]);
        const events = await collect(streamChat({url: "/api/chat/x/stream", body: {}, fetchFn}));
        expect(events.map(e => (e as {type: string}).type)).toEqual(["start", "delta", "done"]);
    });

    it("throws ChatRequestError with a mapped error for non-2xx responses", async () => {
        const fetchFn = async () => new Response(JSON.stringify({code: "rate_limited", message: "x"}), {
            status: 429, headers: {"Content-Type": "application/json", "Retry-After": "12"},
        });
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect(err).toBeInstanceOf(ChatRequestError);
        expect((err as ChatRequestError).info).toMatchObject({kind: "rateLimited", retryAfterSeconds: 12});
    });

    it("maps a 403 with an empty body to a guest error", async () => {
        const fetchFn = async () => new Response(null, {status: 403});
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect((err as ChatRequestError).info.kind).toBe("guest");
    });

    it("wraps fetch network failures as a network ChatRequestError", async () => {
        const fetchFn = async () => { throw new TypeError("Failed to fetch"); };
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect(err).toBeInstanceOf(ChatRequestError);
        expect((err as ChatRequestError).info.kind).toBe("network");
    });

    it("rethrows aborts untouched", async () => {
        const fetchFn = async () => { throw new DOMException("aborted", "AbortError"); };
        const err = await collect(streamChat({url: "/u", body: {}, fetchFn})).catch(e => e);
        expect(isAbortError(err)).toBe(true);
        expect(err).not.toBeInstanceOf(ChatRequestError);
    });

    it("sends a JSON POST with the abort signal", async () => {
        let seen: RequestInit | undefined;
        const controller = new AbortController();
        const fetchFn = async (_u: RequestInfo | URL, init?: RequestInit) => { seen = init; return sseResponse([]); };
        await collect(streamChat({url: "/u", body: {content: "hi"}, signal: controller.signal, fetchFn}));
        expect(seen?.method).toBe("POST");
        expect(seen?.body).toBe('{"content":"hi"}');
        expect(seen?.signal).toBe(controller.signal);
    });
});
