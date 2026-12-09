import {describe, expect, it} from "vitest";
import {readSseFrames, SseParser} from "./sse";

function bodyOf(chunks: string[]): ReadableStream<Uint8Array> {
    const enc = new TextEncoder();
    return new ReadableStream({
        start(c) {
            for (const chunk of chunks) c.enqueue(enc.encode(chunk));
            c.close();
        },
    });
}

describe("SseParser", () => {
    it("parses a complete frame", () => {
        const p = new SseParser();
        expect(p.feed('event: delta\ndata: {"text":"a"}\n\n')).toEqual([{event: "delta", data: '{"text":"a"}'}]);
    });

    it("handles frames split across chunks at arbitrary points", () => {
        const p = new SseParser();
        const out = [
            ...p.feed("event: del"),
            ...p.feed('ta\ndata: {"te'),
            ...p.feed('xt":"a"}\n'),
            ...p.feed("\nevent: done\ndata: {}\n\n"),
        ];
        expect(out).toEqual([
            {event: "delta", data: '{"text":"a"}'},
            {event: "done", data: "{}"},
        ]);
    });

    it("supports CRLF, comments, multi-line data and the default event name", () => {
        const p = new SseParser();
        expect(p.feed(": keep-alive\r\ndata: one\r\ndata: two\r\n\r\n")).toEqual([{event: "message", data: "one\ntwo"}]);
    });

    it("does not emit a frame without data or without the terminating blank line", () => {
        const p = new SseParser();
        expect(p.feed("event: delta\n\n")).toEqual([]);
        expect(p.feed("event: delta\ndata: x\n")).toEqual([]);
    });

    it("strips only one leading space from values", () => {
        const p = new SseParser();
        expect(p.feed("data:  two spaces\n\n")).toEqual([{event: "message", data: " two spaces"}]);
    });
});

describe("readSseFrames", () => {
    it("decodes multi-byte characters split across chunks", async () => {
        const bytes = new TextEncoder().encode('event: delta\ndata: {"text":"héllo"}\n\n');
        const cut = bytes.indexOf(0xc3) + 1; // split inside "é"
        const body = new ReadableStream<Uint8Array>({
            start(c) {
                c.enqueue(bytes.slice(0, cut));
                c.enqueue(bytes.slice(cut));
                c.close();
            },
        });
        const frames = [];
        for await (const f of readSseFrames(body)) frames.push(f);
        expect(frames).toEqual([{event: "delta", data: '{"text":"héllo"}'}]);
    });

    it("yields frames from a stream", async () => {
        const frames = [];
        for await (const f of readSseFrames(bodyOf(["event: start\ndata: {}\n\n", "event: done\ndata: {}\n\n"]))) frames.push(f.event);
        expect(frames).toEqual(["start", "done"]);
    });
});
