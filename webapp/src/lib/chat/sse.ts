export type SseFrame = {event: string; data: string};

/**
 * Incremental Server-Sent-Events parser (the subset ChatService emits: `event:` + `data:` + blank line).
 * Line endings: LF or CRLF. Incomplete trailing frames are never emitted.
 */
export class SseParser {
    private buffer = "";
    private event = "";
    private data: string[] = [];

    feed(chunk: string): SseFrame[] {
        this.buffer += chunk;
        const frames: SseFrame[] = [];
        let newline: number;
        while ((newline = this.buffer.indexOf("\n")) >= 0) {
            let line = this.buffer.slice(0, newline);
            this.buffer = this.buffer.slice(newline + 1);
            if (line.endsWith("\r")) line = line.slice(0, -1);

            if (line === "") {
                if (this.data.length > 0) frames.push({event: this.event || "message", data: this.data.join("\n")});
                this.event = "";
                this.data = [];
                continue;
            }
            if (line.startsWith(":")) continue;

            const colon = line.indexOf(":");
            const field = colon < 0 ? line : line.slice(0, colon);
            let value = colon < 0 ? "" : line.slice(colon + 1);
            if (value.startsWith(" ")) value = value.slice(1);

            if (field === "event") this.event = value;
            else if (field === "data") this.data.push(value);
        }
        return frames;
    }
}

/** Reads an SSE response body to the end, yielding parsed frames. Always releases the reader. */
export async function* readSseFrames(body: ReadableStream<Uint8Array>): AsyncGenerator<SseFrame> {
    const reader = body.getReader();
    const decoder = new TextDecoder();
    const parser = new SseParser();
    try {
        while (true) {
            const {done, value} = await reader.read();
            if (done) break;
            yield* parser.feed(decoder.decode(value, {stream: true}));
        }
        yield* parser.feed(decoder.decode());
    } finally {
        await reader.cancel().catch(() => undefined);
        reader.releaseLock();
    }
}
